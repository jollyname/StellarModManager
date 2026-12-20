using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StellarModManager.Services;
using Xunit;
using Xunit.Abstractions;

namespace StellarModManager.Tests;

/// <summary>Serves a fake GitHub "latest release" answer and asset download.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    internal const string ReleaseUrl = "https://api.test/repos/LavaGang/MelonLoader/releases/latest";
    internal const string AssetUrl = "https://downloads.test/MelonLoader.x64.zip";

    internal byte[] Zip { get; set; } = [];
    internal byte[]? Served { get; set; }
    internal string? Digest { get; set; }
    internal long? Size { get; set; }
    internal string Tag { get; set; } = "v0.7.4";
    internal string AssetName { get; set; } = "MelonLoader.x64.zip";
    internal HttpStatusCode ReleaseStatus { get; set; } = HttpStatusCode.OK;
    internal int Downloads { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsoluteUri == ReleaseUrl)
        {
            if (ReleaseStatus != HttpStatusCode.OK)
                return Task.FromResult(new HttpResponseMessage(ReleaseStatus) { ReasonPhrase = "rate limit exceeded" });
            var json = JsonSerializer.Serialize(new
            {
                tag_name = Tag,
                assets = new object[]
                {
                    new { name = "MelonLoader.Installer.exe", size = 1, browser_download_url = "https://downloads.test/installer.exe", digest = "sha256:00" },
                    new
                    {
                        name = AssetName,
                        size = Size ?? Zip.Length,
                        browser_download_url = AssetUrl,
                        digest = Digest ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Zip))
                    }
                }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }

        if (request.RequestUri.AbsoluteUri == AssetUrl)
        {
            Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Served ?? Zip) });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

public class MelonLoaderInstallerTests(ITestOutputHelper output)
{
    private static readonly Version V074 = new(0, 7, 4, 0);

    private static (MelonLoaderInstaller Installer, FakeGitHub GitHub) Create(byte[]? zip = null)
    {
        var github = new FakeGitHub { Zip = zip ?? TestGame.BuildReleaseZip(V074) };
        return (new MelonLoaderInstaller(MelonLoaderInstaller.CreateClient(github), FakeGitHub.ReleaseUrl), github);
    }

    private static string Snapshot(string root) => string.Join("\n",
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path) + (File.Exists(path) ? "|" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "/"))
            .Order());

    [Fact]
    public async Task Install_IntoVanillaGame_IsVerifiedAndCreatesUserFolders()
    {
        using var game = new TestGame();
        var (installer, _) = Create();
        var result = await installer.InstallAsync(game.Path);

        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal("0.7.4", result.VersionText);
        Assert.Equal("winhttp.dll", result.ProxyFile);
        foreach (var folder in new[] { "Mods", "Plugins", "UserData", "UserLibs" })
            Assert.True(Directory.Exists(game[folder]), folder);
        Assert.Empty(Directory.EnumerateDirectories(game.Path, ".stellar-melonloader-backup-*"));
        Assert.True(new MelonLoaderDetector().Detect(game.Path).IsInstalled);
    }

    [Fact]
    public async Task Repair_Upgrade073To074_RemovesOldProxy_KeepsModsAndSettings()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(new Version(0, 7, 3), "version.dll");
        game.Write("Mods/MyMod.dll", "mod bytes");
        game.Write("Plugins/Plugin.dll", "plugin bytes");
        game.Write("UserData/Loader.cfg", "[console]\nhide_console = false\n");
        game.Write("UserLibs/Lib.dll", "lib");
        game.Write("MelonLoader/Latest.log", "old log");
        File.Delete(game["MelonLoader/net35/MelonLoader.dll"]); // damaged install, so it gets repaired
        var keep = new[] { "Mods/MyMod.dll", "Plugins/Plugin.dll", "UserData/Loader.cfg", "UserLibs/Lib.dll" }
            .ToDictionary(path => path, game.Hash);

        var (installer, _) = Create();
        var result = await installer.InstallAsync(game.Path);

        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal(["winhttp.dll"], result.ProxyFiles);
        Assert.False(File.Exists(game["version.dll"]), "the 0.7.3 proxy must be removed so two loaders don't start");
        foreach (var (path, hash) in keep)
            Assert.Equal(hash, game.Hash(path));
    }

    [Fact]
    public async Task Install_KeepsAMicrosoftVersionDll()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var game = new TestGame();
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "version.dll");
        File.Copy(system, game["version.dll"]);
        var (installer, _) = Create();
        await installer.InstallAsync(game.Path);
        Assert.True(File.Exists(game["version.dll"]));
    }

    [Fact]
    public async Task DigestMismatch_FailsAndLeavesGameUntouched()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(new Version(0, 7, 3), proxy: null);
        var before = Snapshot(game.Path);
        var (installer, github) = Create();
        github.Digest = "sha256:" + new string('0', 64);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(game.Path));
        output.WriteLine(error.Message);
        Assert.Equal(before, Snapshot(game.Path));
    }

    [Fact]
    public async Task TruncatedDownload_FailsAndLeavesGameUntouched()
    {
        using var game = new TestGame();
        var before = Snapshot(game.Path);
        var (installer, github) = Create();
        github.Served = github.Zip[..(github.Zip.Length / 2)];

        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(game.Path));
        Assert.Equal(before, Snapshot(game.Path));
    }

    [Fact]
    public async Task ArchiveWithoutCore_IsRejectedBeforeTouchingGame()
    {
        using var game = new TestGame();
        var before = Snapshot(game.Path);
        var (installer, _) = Create(TestGame.BuildReleaseZip(V074, includeCore: false));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(game.Path));
        output.WriteLine(error.Message);
        Assert.Equal(before, Snapshot(game.Path));
    }

    [Fact]
    public async Task GitHubRateLimit_GivesAClearError()
    {
        using var game = new TestGame();
        var (installer, github) = Create();
        github.ReleaseStatus = HttpStatusCode.Forbidden;
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => installer.InstallAsync(game.Path));
        Assert.Contains("403", error.Message);
        Assert.Equal(0, github.Downloads);
    }

    [Fact]
    public async Task MissingAsset_GivesAClearError()
    {
        using var game = new TestGame();
        var (installer, github) = Create();
        github.AssetName = "MelonLoader.Linux.x64.zip";
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(game.Path));
        Assert.Contains("MelonLoader.x64.zip", error.Message);
    }

    [Fact]
    public async Task FailureAfterRemovingOldFiles_PutsTheOldInstallBack()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(new Version(0, 7, 3), "version.dll");
        File.Delete(game["MelonLoader/Dependencies/SupportModules/Mono.dll"]);
        game.Write("UserLibs", "a file where the UserLibs folder should be"); // makes the final step fail
        var before = Snapshot(game.Path);
        var (installer, _) = Create();

        await Assert.ThrowsAnyAsync<IOException>(() => installer.InstallAsync(game.Path));
        Assert.Equal(before, Snapshot(game.Path));
        Assert.Empty(Directory.EnumerateDirectories(game.Path, ".stellar-melonloader-backup-*"));
    }

    [Fact]
    public async Task NoExecutable_FailsBeforeDownloading()
    {
        using var game = new TestGame(withExecutable: false);
        var (installer, github) = Create();
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(game.Path));
        Assert.Equal(0, github.Downloads);
    }

    [Fact]
    public async Task LatestVersion_IsParsedFromTheTag()
    {
        var (installer, _) = Create();
        Assert.Equal(new Version(0, 7, 4), await installer.GetLatestVersionAsync());
    }

    [Fact]
    public async Task LatestVersion_IsNullWhenGitHubFails()
    {
        var (installer, github) = Create();
        github.ReleaseStatus = HttpStatusCode.ServiceUnavailable;
        Assert.Null(await installer.GetLatestVersionAsync());
    }

    [Theory]
    [InlineData((ushort)0x8664, GameArchitecture.X64)]
    [InlineData((ushort)0x014c, GameArchitecture.X86)]
    [InlineData((ushort)0xAA64, GameArchitecture.Arm64)]
    [InlineData((ushort)0x1234, GameArchitecture.Unknown)]
    public void Architecture_IsReadFromThePeHeader(ushort machine, GameArchitecture expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"smm-pe-{Guid.NewGuid():N}.exe");
        try
        {
            TestGame.WritePe(path, machine);
            Assert.Equal(expected, MelonLoaderInstaller.DetectArchitecture(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Architecture_IsUnknownForNonPeFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), $"smm-pe-{Guid.NewGuid():N}.exe");
        try
        {
            File.WriteAllBytes(path, [1, 2, 3]);
            Assert.Equal(GameArchitecture.Unknown, MelonLoaderInstaller.DetectArchitecture(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Downloads the real latest MelonLoader from GitHub and installs it into a disposable copy-of-the-layout game
    /// folder. Runs only when STELLAR_LIVE_INSTALL_EXE points at a StellarDrive.exe to copy (it is only copied, never run).
    /// </summary>
    [Fact]
    public async Task Live_InstallLatestFromGitHub_IntoDisposableFolder()
    {
        var exe = Environment.GetEnvironmentVariable("STELLAR_LIVE_INSTALL_EXE");
        if (string.IsNullOrEmpty(exe))
            return;
        using var game = new TestGame();
        File.Copy(exe, game["StellarDrive.exe"], overwrite: true);
        var progress = new SynchronousProgress(output.WriteLine);
        var result = await new MelonLoaderInstaller().InstallAsync(game.Path, progress);
        output.WriteLine(result.ToString());
        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.True(new MelonLoaderDetector().Detect(game.Path).IsInstalled);
    }

    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

public class AntivirusErrorTests
{
    [Fact]
    public void RecognizesWindowsVirusErrors()
    {
        Assert.True(MelonLoaderInstaller.IsBlockedByAntivirus(new IOException("blocked", unchecked((int)0x800700E1))));
        Assert.True(MelonLoaderInstaller.IsBlockedByAntivirus(new InvalidOperationException("wrap", new IOException("deleted", unchecked((int)0x800700E2)))));
        Assert.False(MelonLoaderInstaller.IsBlockedByAntivirus(new IOException("sharing violation", unchecked((int)0x80070020))));
        Assert.False(MelonLoaderInstaller.IsBlockedByAntivirus(null));
    }
}
