using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace StellarModManager.Services;

public enum MelonLoaderState
{
    /// <summary>The MelonLoader folder, its core assembly and a loader proxy DLL are all present.</summary>
    Installed,
    /// <summary>There is no MelonLoader folder in the game folder.</summary>
    NotInstalled,
    /// <summary>Some MelonLoader files are present but others it needs to start are missing or unreadable.</summary>
    Incomplete,
    /// <summary>No game folder is selected, or the selected folder does not exist.</summary>
    GameFolderMissing,
    /// <summary>The folder exists but does not contain the game's executable.</summary>
    GameNotFound,
    /// <summary>The game folder or a MelonLoader file could not be read because access was denied.</summary>
    AccessDenied,
    /// <summary>Detection itself failed with an unexpected I/O error.</summary>
    Error
}

/// <summary>The result of inspecting a game folder for MelonLoader.</summary>
public sealed record MelonLoaderDetection(
    MelonLoaderState State,
    string? GamePath,
    Version? Version = null,
    IReadOnlyList<string>? ProxyFiles = null,
    string? CoreAssembly = null,
    IReadOnlyList<string>? Missing = null,
    string? Error = null)
{
    public bool IsInstalled => State == MelonLoaderState.Installed;

    public IReadOnlyList<string> ProxyFiles { get; init; } = ProxyFiles ?? [];

    public IReadOnlyList<string> Missing { get; init; } = Missing ?? [];

    /// <summary>The proxy DLL MelonLoader is loaded through, such as winhttp.dll.</summary>
    public string? ProxyFile => ProxyFiles.Count > 0 ? ProxyFiles[0] : null;

    /// <summary>True when MelonLoader's files are present but no loader proxy DLL is, which is what antivirus quarantine leaves behind.</summary>
    public bool IsProxyMissing => State == MelonLoaderState.Incomplete && ProxyFiles.Count == 0;

    public string? VersionText => Version is null ? null : MelonLoaderDetector.FormatVersion(Version);

    public override string ToString() => State switch
    {
        MelonLoaderState.Installed => $"Installed: MelonLoader {VersionText ?? "(unknown version)"} via {ProxyFile} ({CoreAssembly}) in {GamePath}",
        MelonLoaderState.Incomplete => $"Incomplete in {GamePath}: missing {string.Join(", ", Missing)}" +
            (Version is null ? "" : $"; core version {VersionText}") + (Error is null ? "" : $"; {Error}"),
        _ => $"{State} for {GamePath ?? "(no folder)"}" + (Error is null ? "" : $": {Error}")
    };
}

/// <summary>
/// Works out whether MelonLoader is installed in a game folder.
/// MelonLoader's Windows layout is a "MelonLoader" folder holding the managed core (MelonLoader.dll), and a native
/// bootstrap DLL in the game folder named after a Windows DLL the game loads (the proxy). Which proxy name is used
/// changed in MelonLoader 0.7.4 (version.dll became winhttp.dll), and MelonLoader accepts several names, so the
/// detection accepts every name MelonLoader's bootstrap supports instead of one fixed file.
/// The proxy DLL is only checked for existence and is never opened: opening it can make antivirus software scan and
/// quarantine it, which would break the user's install.
/// </summary>
public sealed class MelonLoaderDetector
{
    internal const string LoaderFolder = "MelonLoader";
    internal const string DefaultProxy = "winhttp.dll";

    /// <summary>
    /// Proxy names MelonLoader's Windows bootstrap accepts (MelonLoader.Bootstrap/Proxy/ProxyMap.cs, v0.7.4),
    /// ordered so the names MelonLoader's own installer uses come first.
    /// </summary>
    internal static readonly string[] ProxyNames =
    [
        "winhttp.dll", "version.dll", "winmm.dll",
        "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "ddraw.dll",
        "dinput.dll", "dinput8.dll", "dsound.dll", "msacm32.dll"
    ];

    /// <summary>Proxy names MelonLoader's installer writes and removes (MelonLoader.Installer MLManager.proxyNames, Windows).</summary>
    internal static readonly string[] InstallerProxyNames = ["version.dll", "winmm.dll", "winhttp.dll"];

    private const string Net35Core = "MelonLoader/net35/MelonLoader.dll";
    private const string Net6Core = "MelonLoader/net6/MelonLoader.dll";
    private const string MonoSupportModule = "MelonLoader/Dependencies/SupportModules/Mono.dll";

    /// <summary>Core assembly locations, newest layout first (same set as MelonLoader.Installer's MLVersion).</summary>
    private static readonly string[] CoreAssemblies =
    [
        Net35Core, Net6Core, "MelonLoader/MelonLoader.dll", "MelonLoader/MelonLoader.ModHandler.dll"
    ];

    /// <summary>Inspects <paramref name="gamePath"/>, which must contain the game's executable.</summary>
    public MelonLoaderDetection Detect(string? gamePath) => Detect(gamePath, GameLocatorService.ExecutableName);

    internal MelonLoaderDetection Detect(string? gamePath, string? executableName)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Path.IsPathFullyQualified(gamePath))
            return new(MelonLoaderState.GameFolderMissing, gamePath);

        try
        {
            if (!Directory.Exists(gamePath))
                return new(MelonLoaderState.GameFolderMissing, gamePath);

            // Listing the folder surfaces permission problems now instead of as "file not found" below.
            using (var entries = Directory.EnumerateFileSystemEntries(gamePath).GetEnumerator())
                entries.MoveNext();

            if (executableName != null && !File.Exists(Path.Combine(gamePath, executableName)))
                return new(MelonLoaderState.GameNotFound, gamePath);

            return InspectLoader(gamePath);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new(MelonLoaderState.AccessDenied, gamePath, Error: ex.Message);
        }
        catch (System.Security.SecurityException ex)
        {
            return new(MelonLoaderState.AccessDenied, gamePath, Error: ex.Message);
        }
        catch (IOException ex)
        {
            return new(MelonLoaderState.Error, gamePath, Error: ex.Message);
        }
    }

    /// <summary>Inspects only the MelonLoader files under <paramref name="root"/>; used for game folders and for staged installs.</summary>
    internal static MelonLoaderDetection InspectLoader(string root)
    {
        var loaderFolder = Path.Combine(root, LoaderFolder);
        if (!Directory.Exists(loaderFolder))
            return new(MelonLoaderState.NotInstalled, root);

        var proxies = ProxyNames.Where(name => File.Exists(Path.Combine(root, name))).ToList();
        var missing = new List<string>();
        string? error = null;

        var core = CoreAssemblies.FirstOrDefault(path => File.Exists(Resolve(root, path)));
        Version? version = null;
        if (core is null)
        {
            missing.Add(Net35Core);
        }
        else
        {
            try
            {
                version = ReadAssemblyVersion(Resolve(root, core));
                if (version is null)
                {
                    missing.Add(core);
                    error = $"{core} is not a readable .NET assembly.";
                }
            }
            catch (BadImageFormatException)
            {
                missing.Add(core);
                error = $"{core} is damaged.";
            }
        }

        // MelonLoader 0.6+ ships a net35 core plus a Mono support module for Mono games such as StellarDrive.
        var isMonoGame = Directory.Exists(Path.Combine(root, "MonoBleedingEdge")) || Directory.Exists(Path.Combine(root, "Mono"));
        var isRuntimeLayout = Directory.Exists(Resolve(root, "MelonLoader/net35")) || Directory.Exists(Resolve(root, "MelonLoader/net6"));
        if (isMonoGame && isRuntimeLayout)
        {
            if (core != null && core != Net35Core && !missing.Contains(Net35Core))
                missing.Add(Net35Core);
            if (!File.Exists(Resolve(root, MonoSupportModule)))
                missing.Add(MonoSupportModule);
        }

        if (proxies.Count == 0)
            missing.Add(DefaultProxy);

        return new(missing.Count == 0 ? MelonLoaderState.Installed : MelonLoaderState.Incomplete,
            root, version, proxies, core, missing, error);
    }

    /// <summary>Reads the assembly version from metadata without loading the assembly.</summary>
    internal static Version? ReadAssemblyVersion(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
            return null;
        var metadata = pe.GetMetadataReader();
        return metadata.IsAssembly ? metadata.GetAssemblyDefinition().Version : null;
    }

    /// <summary>Formats a MelonLoader assembly version the way MelonLoader names its releases (0.7.4, or 0.7.4-ci.N for nightlies).</summary>
    internal static string FormatVersion(Version version) =>
        version.Revision > 0
            ? $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}-ci.{version.Revision}"
            : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    private static string Resolve(string root, string relative) =>
        Path.Combine([root, .. relative.Split('/')]);
}
