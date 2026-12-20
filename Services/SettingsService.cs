using StellarModManager.Models;
using System;
using System.IO;
using System.Text.Json;

namespace StellarModManager.Services;

public class SettingsService
{
    private readonly string _gameProfilePath;
    private readonly string _appSettingsPath;

    public SettingsService() : this(AppPaths.GameProfilePath, AppPaths.AppSettingsPath) { }

    internal SettingsService(string gameProfilePath, string appSettingsPath)
    {
        _gameProfilePath = gameProfilePath;
        _appSettingsPath = appSettingsPath;
    }

    public void SaveGameProfile(GameProfile profile) => Save(_gameProfilePath, profile);

    public GameProfile? LoadGameProfile()
    {
        var profile = Load<GameProfile>(_gameProfilePath);
        return string.IsNullOrWhiteSpace(profile?.GamePath) ? null : profile;
    }

    public void SaveAppSettings(AppSettings settings) => Save(_appSettingsPath, settings);

    public AppSettings LoadAppSettings() =>
        Load<AppSettings>(_appSettingsPath) ?? new AppSettings { Theme = "Purple", CompactModList = true };

    private static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProfileFiles.WriteJson(path, value);
    }

    /// <summary>
    /// Reads a settings file. A damaged file is kept beside the original as .corrupt and defaults are used, instead
    /// of the app failing to start.
    /// </summary>
    private static T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AppLog.Write($"Settings file {path} could not be read ({ex.Message}); using defaults.");
            try
            {
                File.Copy(path, path + ".corrupt", overwrite: true);
            }
            catch (Exception copyFailure) when (copyFailure is IOException or UnauthorizedAccessException) { }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Settings file {path} could not be opened ({ex.Message}); using defaults.");
            return null;
        }
    }
}
