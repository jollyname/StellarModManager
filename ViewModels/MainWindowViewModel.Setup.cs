using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StellarModManager.Models;
using StellarModManager.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace StellarModManager.ViewModels;

public partial class MainWindowViewModel
{
    public IReadOnlyList<GameInstallationInfo> DetectedGameInstalls { get; } = GameLocatorService.Locate();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogsPage))]
    public partial bool SetupRequired { get; set; } = true;

    [ObservableProperty]
    public partial bool IsMelonLoaderValid { get; set; }

    /// <summary>The latest detection result for the selected game folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallMelonLoaderText))]
    public partial MelonLoaderDetection? MelonLoader { get; private set; }

    /// <summary>Second line of the setup status: what is missing, or why detection failed.</summary>
    [ObservableProperty]
    public partial string MelonLoaderDetailText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInstallingMelonLoader { get; set; }

    [ObservableProperty]
    public partial string InstallProgressText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSteamLaunchOptions))]
    public partial string? SteamLaunchOptions { get; private set; }

    public bool HasSteamLaunchOptions => SteamLaunchOptions is not null;

    public string InstallMelonLoaderText => LocalizationService.Instance[
        MelonLoader?.State == MelonLoaderState.Incomplete ? "RepairMelonLoaderAuto" : "InstallMelonLoaderAuto"];

    private readonly MelonLoaderInstaller _melonLoaderInstaller = new();
    private readonly MelonLoaderDetector _melonLoaderDetector = new();
    private Version? _latestMelonLoader;
    private bool _latestMelonLoaderChecked;

    partial void OnGamePathChanged(string value)
    {
        InstallMelonLoaderCommand.NotifyCanExecuteChanged();
        Logs.SetGamePath(value);
    }

    partial void OnIsMelonLoaderValidChanged(bool value)
    {
        CloseSetupCommand.NotifyCanExecuteChanged();
        InstallMelonLoaderCommand.NotifyCanExecuteChanged();
        ApplyAutoCheckTimerState();
    }

    partial void OnIsInstallingMelonLoaderChanged(bool value)
    {
        InstallMelonLoaderCommand.NotifyCanExecuteChanged();
        RecheckMelonLoaderCommand.NotifyCanExecuteChanged();
    }

    private bool ResolveGameFolder(string path)
    {
        GameProcess = null;
        GamePath = path;
        RefreshMelonLoaderStatus();
        return IsMelonLoaderValid;
    }

    /// <summary>Inspects the selected game folder again and updates every piece of UI that depends on it.</summary>
    private MelonLoaderDetection RefreshMelonLoaderStatus()
    {
        var detection = GameLocatorService.IsSupportedPlatform
            ? _melonLoaderDetector.Detect(GamePath)
            : new MelonLoaderDetection(MelonLoaderState.GameNotFound, GamePath);
        if (MelonLoader is null || MelonLoader.ToString() != detection.ToString())
            AppLog.Write($"MelonLoader detection: {detection}");

        MelonLoader = detection;
        IsMelonLoaderValid = detection.IsInstalled;
        var executable = GameLocatorService.FindExecutable(GamePath);
        SteamLaunchOptions = executable is null ? null : GameLaunchService.GetSteamLaunchOptions(executable, detection.ProxyFile);
        UpdateMelonLoaderStatusText();
        InstallMelonLoaderCommand.NotifyCanExecuteChanged();
        return detection;
    }

    private void UpdateMelonLoaderStatusText()
    {
        var loc = LocalizationService.Instance;
        var detection = MelonLoader;
        if (detection is null)
        {
            MelonLoaderStatusText = "";
            MelonLoaderDetailText = "";
            return;
        }

        MelonLoaderStatusText = detection.State switch
        {
            MelonLoaderState.Installed => detection.VersionText is { } version
                ? loc.Format("MelonLoaderInstalledVersionStatus", version, detection.ProxyFile ?? "")
                : loc["MelonLoaderInstalledStatus"],
            MelonLoaderState.NotInstalled => loc["MelonLoaderMissingStatus"],
            MelonLoaderState.Incomplete => loc["MelonLoaderIncompleteStatus"],
            MelonLoaderState.GameFolderMissing => loc["StatusGameFolderMissing"],
            MelonLoaderState.GameNotFound => loc[GameLocatorService.IsSupportedPlatform ? "StatusGameNotFound" : "StatusUnsupportedGameBuild"],
            MelonLoaderState.AccessDenied => loc.Format("StatusGameFolderAccessDenied", detection.Error ?? ""),
            _ => loc.Format("StatusMelonLoaderDetectionFailed", detection.Error ?? "")
        };

        var details = new List<string>();
        if (detection.State == MelonLoaderState.Incomplete)
        {
            details.Add(loc.Format("MelonLoaderMissingFiles", string.Join(", ", detection.Missing)));
            if (detection.IsProxyMissing)
                details.Add(loc["MelonLoaderProxyMissingHint"]);
            if (detection.Error is { } error)
                details.Add(error);
        }
        else if (detection.IsInstalled && detection.Version is { } installed && _latestMelonLoader is { } latest &&
                 new Version(latest.Major, latest.Minor, Math.Max(latest.Build, 0)) >
                 new Version(installed.Major, installed.Minor, Math.Max(installed.Build, 0)))
        {
            details.Add(loc.Format("MelonLoaderOutdatedHint", MelonLoaderDetector.FormatVersion(latest)));
        }
        MelonLoaderDetailText = string.Join("\n", details);
    }

    /// <summary>Looks up the newest MelonLoader release once per session, to tell the user an update exists. Never installs it.</summary>
    private async Task CheckLatestMelonLoaderAsync()
    {
        if (_latestMelonLoaderChecked)
            return;
        _latestMelonLoaderChecked = true;
        _latestMelonLoader = await _melonLoaderInstaller.GetLatestVersionAsync();
        UpdateMelonLoaderStatusText();
    }

    [RelayCommand]
    private async Task CopySteamLaunchOptions()
    {
        if (SteamLaunchOptions is not { } options ||
            App.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow.Clipboard: { } clipboard })
            return;
        try
        {
            await clipboard.SetTextAsync(options);
            ReportSuccess("StatusSteamLaunchOptionsCopied");
        }
        catch (Exception ex)
        {
            ReportError("StatusSteamLaunchOptionsCopyFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void SelectSuggestedFolder(GameInstallationInfo info) => UseGameFolder(info.Directory.FullName);

    [RelayCommand]
    private async Task SelectGameFolder()
    {
        Window? window = null;
        if (App.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            window = desktop.MainWindow;
        }

        if (window == null || IsModOperationInProgress)
            return;

        if (!TryBeginModOperation(requireProfile: false))
            return;
        try
        {
            var folders = await window.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions
                {
                    Title = LocalizationService.Instance["SelectStellarDriveFolder"],
                    AllowMultiple = false
                });

            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
                SetGameFolder(path);
        }
        finally
        {
            IsModOperationInProgress = false;
        }
    }

    private void UseGameFolder(string path)
    {
        if (!TryBeginModOperation(requireProfile: false))
            return;
        try
        {
            SetGameFolder(path);
        }
        finally
        {
            IsModOperationInProgress = false;
        }
    }

    private void SetGameFolder(string path)
    {
        // Accept a folder inside the game folder (Mods, StellarDrive_Data...) or the library folder holding it.
        var gameFolder = GameLocatorService.FindGameFolder(path) ?? path;
        if (!ProfileFiles.PathComparer.Equals(gameFolder, path))
            AppLog.Write($"Selected {path}; using game folder {gameFolder}");

        if (ResolveGameFolder(gameFolder))
            OpenSelectedGame();
        else
        {
            ClearGameProfiles();
            SetupRequired = true;
        }
    }

    /// <summary>Opens the mod profiles of a game folder whose MelonLoader install was verified, and remembers the folder.</summary>
    private void OpenSelectedGame()
    {
        if (SetupRequired)
            _ = CheckLatestMelonLoaderAsync();
        SyncMelonLoaderConsoleSetting();
        OpenGameProfiles(GamePath, _settingsService.LoadGameProfile()?.GamePath);
        _settingsService.SaveGameProfile(new GameProfile { GamePath = GamePath });
        SearchGameProcessIfNull();
    }

    private bool CanRecheckMelonLoader() => !IsInstallingMelonLoader;

    /// <summary>Checks the game folder again, for example after installing or restoring MelonLoader outside the manager.</summary>
    [RelayCommand(CanExecute = nameof(CanRecheckMelonLoader))]
    private void RecheckMelonLoader()
    {
        if (IsModOperationInProgress || IsInstallingMelonLoader)
            return;

        var wasValid = IsMelonLoaderValid && _profileStore != null;
        if (RefreshMelonLoaderStatus().IsInstalled)
        {
            if (!wasValid)
                OpenSelectedGame();
        }
        else if (!SetupRequired)
        {
            SetupRequired = true;
        }
    }

    /// <summary>
    /// Called when the window regains focus. MelonLoader can change while the manager is in the background (installed
    /// by hand, updated, or removed by antivirus software), so the status is checked again instead of trusting the
    /// result from startup.
    /// </summary>
    public void OnWindowActivated()
    {
        if (IsModOperationInProgress || IsInstallingMelonLoader || GameLocatorService.FindExecutable(GamePath) is null)
            return;

        var before = MelonLoader;
        var after = RefreshMelonLoaderStatus();
        if (before?.ToString() == after.ToString())
            return;

        if (after.IsInstalled && _profileStore == null)
        {
            OpenSelectedGame();
        }
        else if (!after.IsInstalled && !SetupRequired)
        {
            SetupRequired = true;
            ReportError("StatusMelonLoaderLost");
        }
    }

    private bool CanInstallMelonLoader() =>
        !IsMelonLoaderValid && !IsInstallingMelonLoader && GameLocatorService.FindExecutable(GamePath) is not null;

    [RelayCommand(CanExecute = nameof(CanInstallMelonLoader))]
    private async Task InstallMelonLoader()
    {
        if (GameLocatorService.FindExecutable(GamePath) is not { } game || !TryBeginModOperation(requireProfile: false))
            return;

        // The folder may have changed since it was last checked; never reinstall over a working MelonLoader.
        if (RefreshMelonLoaderStatus().IsInstalled)
        {
            IsModOperationInProgress = false;
            OpenSelectedGame();
            return;
        }

        IsInstallingMelonLoader = true;
        InstallProgressText = LocalizationService.Instance["LoaderProgressStarting"];

        try
        {
            using (var running = GameLaunchService.DetectExisting(game))
            {
                if (running is not null)
                {
                    MelonLoaderStatusText = LocalizationService.Instance["StatusLoaderGameRunning"];
                    return;
                }
            }

            var progress = new Progress<string>(text => InstallProgressText = text);
            await _melonLoaderInstaller.InstallAsync(GamePath, progress);
        }
        catch (Exception ex)
        {
            AppLog.Write($"MelonLoader install failed: {ex}");
            RefreshMelonLoaderStatus();
            MelonLoaderStatusText = MelonLoaderInstaller.IsBlockedByAntivirus(ex)
                ? LocalizationService.Instance["LoaderErrorBlockedByAntivirus"]
                : LocalizationService.Instance.Format("StatusLoaderInstallFailed", ex.Message);
            return;
        }
        finally
        {
            IsInstallingMelonLoader = false;
            IsModOperationInProgress = false;
        }

        // Success is what the game folder says now, not what the installer reported.
        if (RefreshMelonLoaderStatus().IsInstalled)
            OpenSelectedGame();
    }

    [RelayCommand(CanExecute = nameof(IsMelonLoaderValid))]
    private void CloseSetup()
    {
        if (IsModOperationInProgress)
            return;
        SetupRequired = false;
        _ = RefreshMods();
    }
}
