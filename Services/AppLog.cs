using System;
using System.Globalization;
using System.IO;

namespace StellarModManager.Services;

internal enum AppLogLevel
{
    Info,
    Warning,
    Error
}

/// <summary>
/// Log in %LOCALAPPDATA%\StellarModManager\manager.log (on macOS, same folder but under LocalApplicationData)
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    internal static string LogPath { get; } = Path.Combine(AppPaths.UserDataDirectory, "manager.log");

    internal static void Write(string message, AppLogLevel level)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

                // Rotate log if it exceeds MaxBytes
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);

                File.AppendAllText(LogPath, $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] [{level}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"StellarModManager log write failed: {ex.Message}");
        }
    }
}
