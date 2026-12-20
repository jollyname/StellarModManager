using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using StellarModManager.Services;
using Xunit;
using Xunit.Abstractions;

namespace StellarModManager.Tests;

public class MelonLoaderDetectorTests(ITestOutputHelper output)
{
    private static readonly Version V074 = new(0, 7, 4, 0);
    private static readonly Version V073 = new(0, 7, 3, 0);
    private readonly MelonLoaderDetector _detector = new();

    [Fact]
    public void NotInstalled_WhenOnlyTheGameIsPresent()
    {
        using var game = new TestGame();
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.NotInstalled, result.State);
        Assert.False(result.IsInstalled);
    }

    [Fact]
    public void Installed_MelonLoader074_WithWinHttpProxy()
    {
        // The reported failure: MelonLoader 0.7.4 installs winhttp.dll, and StellarModManager 2.6.0 only accepted version.dll.
        using var game = new TestGame();
        game.InstallMelonLoader(V074, "winhttp.dll");
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal("0.7.4", result.VersionText);
        Assert.Equal("winhttp.dll", result.ProxyFile);
        Assert.Equal("MelonLoader/net35/MelonLoader.dll", result.CoreAssembly);
    }

    [Fact]
    public void Installed_MelonLoader073_WithVersionProxy()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V073, "version.dll");
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal("0.7.3", result.VersionText);
        Assert.Equal("version.dll", result.ProxyFile);
    }

    [Theory]
    [InlineData("winmm.dll")]
    [InlineData("dinput8.dll")]
    [InlineData("d3d11.dll")]
    [InlineData("dsound.dll")]
    public void Installed_WithAnyProxyNameMelonLoaderSupports(string proxy)
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074, proxy);
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal(proxy, result.ProxyFile);
    }

    [Fact]
    public void Installed_ReportsEveryProxyFound_WinHttpFirst()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074, "version.dll");
        game.Write("winhttp.dll");
        var result = _detector.Detect(game.Path);
        Assert.Equal(["winhttp.dll", "version.dll"], result.ProxyFiles);
    }

    [Fact]
    public void Installed_NightlyVersionIsFormattedLikeMelonLoader()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(new Version(0, 7, 5, 12));
        Assert.Equal("0.7.5-ci.12", _detector.Detect(game.Path).VersionText);
    }

    [Fact]
    public void Installed_Legacy05Layout()
    {
        using var game = new TestGame(mono: false);
        TestGame.WriteAssembly(game["MelonLoader/MelonLoader.dll"], "MelonLoader", new Version(0, 5, 7, 0));
        game.Write("version.dll");
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Installed, result.State);
        Assert.Equal("0.5.7", result.VersionText);
    }

    [Fact]
    public void Incomplete_WhenProxyWasRemoved_LikeAntivirusQuarantine()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074, proxy: null);
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Incomplete, result.State);
        Assert.True(result.IsProxyMissing);
        Assert.Contains("winhttp.dll", result.Missing);
        Assert.Equal("0.7.4", result.VersionText);
    }

    [Fact]
    public void Incomplete_WhenCoreAssemblyIsMissing()
    {
        using var game = new TestGame();
        Directory.CreateDirectory(game["MelonLoader"]);
        game.Write("winhttp.dll");
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Incomplete, result.State);
        Assert.Contains("MelonLoader/net35/MelonLoader.dll", result.Missing);
        Assert.False(result.IsProxyMissing);
    }

    [Fact]
    public void Incomplete_WhenCoreAssemblyIsDamaged()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074);
        File.WriteAllBytes(game["MelonLoader/net35/MelonLoader.dll"], [1, 2, 3, 4]);
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Incomplete, result.State);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Incomplete_WhenMonoRuntimeFilesAreMissing()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074);
        File.Delete(game["MelonLoader/net35/MelonLoader.dll"]);
        File.Delete(game["MelonLoader/Dependencies/SupportModules/Mono.dll"]);
        var result = _detector.Detect(game.Path);
        Assert.Equal(MelonLoaderState.Incomplete, result.State);
        Assert.Contains("MelonLoader/net35/MelonLoader.dll", result.Missing);
        Assert.Contains("MelonLoader/Dependencies/SupportModules/Mono.dll", result.Missing);
    }

    [Fact]
    public void NotInstalled_WhenOnlyAnUnrelatedProxyNamedDllExists()
    {
        // A ReShade d3d11.dll or a leftover version.dll without the MelonLoader folder is not MelonLoader.
        using var game = new TestGame();
        game.Write("d3d11.dll");
        game.Write("version.dll");
        Assert.Equal(MelonLoaderState.NotInstalled, _detector.Detect(game.Path).State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative\\folder")]
    [InlineData("No game selected")]
    public void GameFolderMissing_ForUnusablePaths(string? path) =>
        Assert.Equal(MelonLoaderState.GameFolderMissing, _detector.Detect(path).State);

    [Fact]
    public void GameFolderMissing_WhenTheFolderWasDeleted()
    {
        var game = new TestGame();
        game.InstallMelonLoader(V074);
        var path = game.Path;
        game.Dispose();
        Assert.Equal(MelonLoaderState.GameFolderMissing, _detector.Detect(path).State);
    }

    [Fact]
    public void GameNotFound_WhenExecutableIsMissing()
    {
        using var game = new TestGame(withExecutable: false);
        game.InstallMelonLoader(V074);
        Assert.Equal(MelonLoaderState.GameNotFound, _detector.Detect(game.Path).State);
    }

    [Fact]
    public void Detects_WithTrailingSeparator()
    {
        using var game = new TestGame();
        game.InstallMelonLoader(V074);
        Assert.True(_detector.Detect(game.Path + Path.DirectorySeparatorChar).IsInstalled);
    }

    [Fact]
    public void Detects_CaseInsensitively_OnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var game = new TestGame();
        game.InstallMelonLoader(V074, proxy: null);
        game.Write("WINHTTP.DLL");
        Directory.Move(game["MelonLoader"], game["melonloader-tmp"]);
        Directory.Move(game["melonloader-tmp"], game["melonloader"]);
        Assert.True(_detector.Detect(game.Path).IsInstalled);
    }

    [Fact]
    public void Refresh_ReflectsInstallAndRemovalWithoutCaching()
    {
        using var game = new TestGame();
        Assert.Equal(MelonLoaderState.NotInstalled, _detector.Detect(game.Path).State);
        game.InstallMelonLoader(V074);
        Assert.Equal(MelonLoaderState.Installed, _detector.Detect(game.Path).State);
        File.Delete(game["winhttp.dll"]);
        Assert.Equal(MelonLoaderState.Incomplete, _detector.Detect(game.Path).State);
        Directory.Delete(game["MelonLoader"], recursive: true);
        Assert.Equal(MelonLoaderState.NotInstalled, _detector.Detect(game.Path).State);
    }

    [Fact]
    public void ChangingGameFolder_ChecksTheNewFolder()
    {
        using var modded = new TestGame();
        using var vanilla = new TestGame();
        modded.InstallMelonLoader(V074);
        Assert.True(_detector.Detect(modded.Path).IsInstalled);
        Assert.Equal(MelonLoaderState.NotInstalled, _detector.Detect(vanilla.Path).State);
    }

    [Fact]
    public void AccessDenied_WhenTheFolderCannotBeListed()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var game = new TestGame();
        game.InstallMelonLoader(V074);
        var rule = DenyList(game.Path);
        try
        {
            var result = _detector.Detect(game.Path);
            Assert.Equal(MelonLoaderState.AccessDenied, result.State);
        }
        finally
        {
            RemoveRule(game.Path, rule);
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule DenyList(string path)
    {
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var info = new DirectoryInfo(path);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(rule);
        info.SetAccessControl(acl);
        return rule;
    }

    [SupportedOSPlatform("windows")]
    private static void RemoveRule(string path, FileSystemAccessRule rule)
    {
        var info = new DirectoryInfo(path);
        var acl = info.GetAccessControl();
        acl.RemoveAccessRule(rule);
        info.SetAccessControl(acl);
    }

    [Fact]
    public void ProxyIsNeverOpened()
    {
        // Opening the proxy can make antivirus quarantine it. Hold it open exclusively: detection must still succeed.
        using var game = new TestGame();
        game.InstallMelonLoader(V074);
        using var exclusive = new FileStream(game["winhttp.dll"], FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(_detector.Detect(game.Path).IsInstalled);
    }

    /// <summary>
    /// Read-only check of a real game folder, run only when STELLAR_REAL_GAME_PATH is set. Nothing is written there.
    /// </summary>
    [Fact]
    public void RealGameFolder_ReadOnly()
    {
        var path = Environment.GetEnvironmentVariable("STELLAR_REAL_GAME_PATH");
        if (string.IsNullOrEmpty(path))
            return;
        var before = Snapshot(path);
        var result = _detector.Detect(path);
        output.WriteLine(result.ToString());
        output.WriteLine($"Proxies: {string.Join(", ", result.ProxyFiles)}; missing: {string.Join(", ", result.Missing)}");
        Assert.NotEqual(MelonLoaderState.GameFolderMissing, result.State);
        Assert.NotEqual(MelonLoaderState.GameNotFound, result.State);
        Assert.Equal(before, Snapshot(path));
    }

    private static string Snapshot(string path) => string.Join("\n",
        Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)
            .Where(entry => !entry.Contains($"{Path.DirectorySeparatorChar}Logs{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Select(entry => new FileInfo(entry))
            .Select(info => $"{info.FullName}|{(info.Attributes.HasFlag(FileAttributes.Directory) ? -1 : info.Length)}|{info.LastWriteTimeUtc.Ticks}")
            .Order());
}

public class RealSetupTests(ITestOutputHelper output)
{
    /// <summary>
    /// Read-only: lists the mods the Library page would show for a real game folder. Runs only when
    /// STELLAR_REAL_GAME_PATH is set; asserts nothing in the folder changed.
    /// </summary>
    [Fact]
    public void RealGameFolder_ExistingModsAreRecognized()
    {
        var path = Environment.GetEnvironmentVariable("STELLAR_REAL_GAME_PATH");
        if (string.IsNullOrEmpty(path))
            return;
        var before = Directory.GetFiles(Path.Combine(path, "Mods")).Select(f => $"{f}|{new FileInfo(f).Length}|{File.GetLastWriteTimeUtc(f).Ticks}").ToArray();
        var mods = ExternalModScanner.Scan(path, new(ProfileFiles.PathComparer));
        foreach (var mod in mods)
            output.WriteLine($"{mod.ExternalPath}: {mod.Name} {mod.Version} by {mod.Author}");
        Assert.NotEmpty(mods);
        var after = Directory.GetFiles(Path.Combine(path, "Mods")).Select(f => $"{f}|{new FileInfo(f).Length}|{File.GetLastWriteTimeUtc(f).Ticks}").ToArray();
        Assert.Equal(before, after);
    }
}
