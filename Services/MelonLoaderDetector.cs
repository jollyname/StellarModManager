using System.IO;
using System.Linq;

namespace StellarModManager.Services;

public enum MelonLoaderStatus
{
    Installed,
    NotInstalled
}

public class MelonLoaderDetector
{
    // List of proxy DLL names used by MelonLoader
    internal static readonly string[] ProxyNames =
    [
        "winhttp.dll", "version.dll", "winmm.dll",
        "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "ddraw.dll",
        "dinput.dll", "dinput8.dll", "dsound.dll", "msacm32.dll"
    ];

    public static string? ProxyFile;

    public MelonLoaderStatus CheckInstallation(string gamePath)
    {
        bool melonLoaderFolder = Directory.Exists(Path.Combine(gamePath, "MelonLoader"));

        ProxyFile = ProxyNames.FirstOrDefault(proxy => File.Exists(Path.Combine(gamePath, proxy)));

        if (melonLoaderFolder && ProxyFile != null)
        {
            return MelonLoaderStatus.Installed;
        }

        return MelonLoaderStatus.NotInstalled;
    }
}
