using System;
using System.Globalization;
using System.IO;

namespace StellarModManager.Services;

/// <summary>
/// Log in %LOCALAPPDATA%\StellarModManager\manager.log (on macOS, same folder but under LocalApplicationData)
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    internal static string LogPath { get; set; } = Path.Combine(AppPaths.UserDataDirectory, "manager.log");

    internal static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);

                File.AppendAllText(LogPath, $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"StellarModManager log write failed: {ex.Message}");
        }
    }
}
