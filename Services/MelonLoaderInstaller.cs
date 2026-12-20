using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StellarModManager.Services;

public enum GameArchitecture
{
    Unknown,
    X86,
    X64,
    Arm64
}

/// <summary>A MelonLoader release as published on GitHub.</summary>
internal sealed record MelonLoaderRelease(string Tag, string AssetName, string DownloadUrl, long Size, string? Sha256)
{
    internal string VersionText => Tag.TrimStart('v', 'V');
}

/// <summary>
/// Installs or repairs MelonLoader in a game folder. The release zip is downloaded, checked against GitHub's size and
/// SHA-256 digest, extracted to a staging folder and inspected there before the game folder is touched. Like
/// MelonLoader's own installer, the previous loader files (the MelonLoader folder and old proxy DLLs) are removed
/// first, and Mods, Plugins, UserData and UserLibs are kept. The old loader files are moved aside and put back if the
/// install fails, and success is only reported once the game folder itself passes detection.
/// </summary>
public class MelonLoaderInstaller
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/LavaGang/MelonLoader/releases/latest";
    private static readonly string[] UserFolders = ["UserData", "UserLibs", "Mods", "Plugins"];

    private static readonly HttpClient SharedClient = CreateClient(new HttpClientHandler());

    private readonly HttpClient _client;
    private readonly string _releaseUrl;

    public MelonLoaderInstaller() : this(SharedClient, LatestReleaseUrl) { }

    internal MelonLoaderInstaller(HttpClient client, string releaseUrl)
    {
        _client = client;
        _releaseUrl = releaseUrl;
    }

    internal static HttpClient CreateClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("StellarModManager");
        return client;
    }

    public async Task<MelonLoaderDetection> InstallAsync(string gamePath, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        progress?.Report(loc["LoaderProgressLocating"]);

        string exePath = FindGameExecutable(gamePath) ?? throw new InvalidOperationException(loc["StatusGameNotFound"]);
        GameArchitecture architecture = DetectArchitecture(exePath);
        string assetName = architecture switch
        {
            GameArchitecture.X64 => "MelonLoader.x64.zip",
            GameArchitecture.X86 => "MelonLoader.x86.zip",
            GameArchitecture.Arm64 => "MelonLoader.arm64.zip",
            _ => throw new InvalidOperationException(loc["LoaderErrorArchitecture"])
        };

        progress?.Report(loc["LoaderProgressFetching"]);
        var release = await GetLatestReleaseAsync(assetName, cancellationToken);
        AppLog.Write($"MelonLoader install: {architecture} game {exePath}; release {release.Tag} asset {release.AssetName} ({release.Size} bytes, digest {release.Sha256 ?? "none"})");

        var work = Directory.CreateTempSubdirectory("stellar-melonloader-").FullName;
        try
        {
            var zip = Path.Combine(work, release.AssetName);
            progress?.Report(loc.Format("LoaderProgressDownloading", release.VersionText));
            await DownloadAsync(release, zip, cancellationToken);

            progress?.Report(loc["LoaderProgressVerifying"]);
            var staging = Path.Combine(work, "staging");
            ZipFile.ExtractToDirectory(zip, staging);
            var staged = MelonLoaderDetector.InspectLoader(staging);
            if (staged.Missing.Except([MelonLoaderDetector.DefaultProxy]).Any() || staged.ProxyFiles.Count == 0 || staged.Version is null)
                throw new InvalidDataException(loc.Format("LoaderErrorBadArchive", release.AssetName, string.Join(", ", staged.Missing)));

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(loc.Format("LoaderProgressInstalling", release.VersionText));
            var result = ReplaceLoaderFiles(gamePath, staging, staged);
            AppLog.Write($"MelonLoader install finished: {result}");
            progress?.Report(loc.Format("LoaderProgressDone", result.VersionText ?? release.VersionText));
            return result;
        }
        finally
        {
            ProfileFiles.TryDeleteDirectory(work);
        }
    }

    /// <summary>Swaps the old loader files for the staged ones, restoring the old ones if anything fails.</summary>
    internal static MelonLoaderDetection ReplaceLoaderFiles(string gamePath, string staging, MelonLoaderDetection staged)
    {
        var backup = Path.Combine(gamePath, $".stellar-melonloader-backup-{Guid.NewGuid():N}");
        var moved = new List<(string Live, string Saved)>();
        var created = new List<string>();
        var createdFolders = new List<string>();
        try
        {
            Directory.CreateDirectory(backup);
            foreach (var name in OldLoaderEntries(gamePath).ToList())
            {
                var live = Path.Combine(gamePath, name);
                var saved = Path.Combine(backup, name);
                if (Directory.Exists(live))
                    Directory.Move(live, saved);
                else
                    File.Move(live, saved);
                moved.Add((live, saved));
            }

            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(gamePath, Path.GetRelativePath(staging, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: true);
                created.Add(destination);
            }

            foreach (var folder in UserFolders)
            {
                var path = Path.Combine(gamePath, folder);
                if (Directory.Exists(path))
                    continue;
                Directory.CreateDirectory(path);
                createdFolders.Add(path);
            }

            var result = new MelonLoaderDetector().Detect(gamePath, executableName: null);
            if (!result.IsInstalled || result.Version != staged.Version)
                throw new IOException(LocalizationService.Instance.Format("LoaderErrorVerifyFailed", result.ToString()));

            ProfileFiles.TryDeleteDirectory(backup);
            return result;
        }
        catch
        {
            Restore(gamePath, moved, created);
            foreach (var folder in createdFolders)
            {
                try { Directory.Delete(folder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            ProfileFiles.TryDeleteDirectory(backup);
            throw;
        }
    }

    private static void Restore(string gamePath, List<(string Live, string Saved)> moved, List<string> created)
    {
        foreach (var file in created)
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        ProfileFiles.TryDeleteDirectory(Path.Combine(gamePath, MelonLoaderDetector.LoaderFolder));

        for (var index = moved.Count - 1; index >= 0; index--)
        {
            var (live, saved) = moved[index];
            try
            {
                if (Directory.Exists(saved))
                    Directory.Move(saved, live);
                else if (File.Exists(saved))
                    File.Move(saved, live, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"Could not restore {live} from {saved}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// What MelonLoader's installer removes before installing (MLManager.Uninstall on Windows): the MelonLoader
    /// folder, its proxy DLLs and their .dbg files unless the DLL is Microsoft's, and dobby.dll from 0.5/0.6.
    /// </summary>
    internal static IEnumerable<string> OldLoaderEntries(string gamePath)
    {
        if (Directory.Exists(Path.Combine(gamePath, MelonLoaderDetector.LoaderFolder)))
            yield return MelonLoaderDetector.LoaderFolder;

        foreach (var proxy in MelonLoaderDetector.InstallerProxyNames)
        {
            if (File.Exists(Path.Combine(gamePath, proxy + ".dbg")))
                yield return proxy + ".dbg";
            var path = Path.Combine(gamePath, proxy);
            if (File.Exists(path) && !IsMicrosoftFile(path))
                yield return proxy;
        }

        if (File.Exists(Path.Combine(gamePath, "dobby.dll")))
            yield return "dobby.dll";
    }

    private static bool IsMicrosoftFile(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).LegalCopyright?.Contains("Microsoft", StringComparison.Ordinal) == true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when Windows refused a file because antivirus software flagged it (ERROR_VIRUS_INFECTED = 225,
    /// ERROR_VIRUS_DELETED = 226). Windows Security currently flags MelonLoader 0.7.4's winhttp.dll this way.
    /// </summary>
    internal static bool IsBlockedByAntivirus(Exception? exception)
    {
        for (var ex = exception; ex != null; ex = ex.InnerException)
        {
            if (ex is IOException && (ex.HResult & 0xFFFF) is 225 or 226)
                return true;
        }
        return false;
    }

    internal static string? FindGameExecutable(string gamePath)
    {
        if (!Directory.Exists(gamePath))
            return null;

        var known = Path.Combine(gamePath, GameLocatorService.ExecutableName);
        if (File.Exists(known))
            return known;

        // Unity games keep their data in "<ExecutableName>_Data" beside the executable.
        foreach (var exe in Directory.GetFiles(gamePath, "*.exe"))
        {
            if (Directory.Exists(Path.Combine(gamePath, $"{Path.GetFileNameWithoutExtension(exe)}_Data")))
                return exe;
        }

        return null;
    }

    internal static GameArchitecture DetectArchitecture(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new BinaryReader(fs);

            fs.Seek(0x3C, SeekOrigin.Begin);
            int peOffset = reader.ReadInt32();
            if (peOffset <= 0 || peOffset > fs.Length - 6)
                return GameArchitecture.Unknown;

            fs.Seek(peOffset, SeekOrigin.Begin);
            if (reader.ReadUInt32() != 0x00004550) // "PE\0\0"
                return GameArchitecture.Unknown;
            ushort machine = reader.ReadUInt16();

            return machine switch
            {
                0x8664 => GameArchitecture.X64,
                0x014c => GameArchitecture.X86,
                0xAA64 => GameArchitecture.Arm64,
                _ => GameArchitecture.Unknown
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return GameArchitecture.Unknown;
        }
    }

    internal async Task<MelonLoaderRelease> GetLatestReleaseAsync(string assetName, CancellationToken cancellationToken = default)
    {
        using var response = await _client.GetAsync(_releaseUrl, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(LocalizationService.Instance.Format("LoaderErrorReleaseQuery", (int)response.StatusCode, response.ReasonPhrase ?? ""));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(asset.GetProperty("name").GetString(), assetName, StringComparison.OrdinalIgnoreCase))
                continue;

            var url = asset.GetProperty("browser_download_url").GetString();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The MelonLoader release asset has no HTTPS download URL.");

            string? sha256 = null;
            if (asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } value &&
                value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                sha256 = value["sha256:".Length..].ToLowerInvariant();

            var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var bytes) ? bytes : -1;
            return new MelonLoaderRelease(tag ?? "latest", assetName, url!, size, sha256);
        }

        throw new InvalidOperationException(LocalizationService.Instance.Format("LoaderErrorNoAsset", assetName, tag ?? "latest"));
    }

    private async Task DownloadAsync(MelonLoaderRelease release, string destination, CancellationToken cancellationToken)
    {
        using var response = await _client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using (var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var fileStream = File.Create(destination))
            await contentStream.CopyToAsync(fileStream, cancellationToken);

        var length = new FileInfo(destination).Length;
        if (release.Size >= 0 && length != release.Size)
            throw new InvalidDataException(LocalizationService.Instance.Format("LoaderErrorDownloadSize", length, release.Size));

        if (release.Sha256 is { } expected)
        {
            await using var stream = File.OpenRead(destination);
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            if (actual != expected)
                throw new InvalidDataException(LocalizationService.Instance["LoaderErrorDownloadHash"]);
        }
    }

    /// <summary>The newest MelonLoader release, for telling the user an update exists; null when it cannot be fetched.</summary>
    public async Task<Version?> GetLatestVersionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _client.GetAsync(_releaseUrl, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
            var core = tag?.Split('-', '+')[0];
            return Version.TryParse(core, out var version) ? version : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            AppLog.Write($"Could not check the latest MelonLoader version: {ex.Message}");
            return null;
        }
    }
}
