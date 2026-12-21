using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StellarModManager.Services;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace StellarModManager.ViewModels;

public partial class MainWindowViewModel
{
    private Process? GameProcess
    {
        get;
        set
        {
            if (field == value)
                return;

            if (field is { } previous)
            {
                previous.Exited -= OnExitGameProcess;
                previous.Dispose();
            }

            field = value;
            IsGameRunning = value is not null;

            if (value is not null)
            {
                value.Exited += OnExitGameProcess;
                try
                {
                    value.EnableRaisingEvents = true;
                }
                catch (InvalidOperationException)
                {
                    GameProcess = null;
                }
            }
        }
    }

    [ObservableProperty]
    public partial bool IsGameRunning { get; private set; }

    private void OnExitGameProcess(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(sender, GameProcess))
                GameProcess = null;
        });
    }

    [RelayCommand]
    private async Task ToggleGame()
    {
        if (!TryBeginModOperation(requireProfile: !IsGameRunning))
            return;

        try
        {
            if (IsGameRunning)
                StopGame();
            else
                await LaunchGame();
        }
        finally
        {
            IsModOperationInProgress = false;
        }
    }

    private async Task LaunchGame()
    {
        if (GameLocatorService.FindExecutable(GamePath) is not { } game)
        {
            ReportError("StatusGameNotFound");
            AppLog.Write($"Could not launch the game: executable not found at {GamePath}", AppLogLevel.Error);
            return;
        }

        // Launching without MelonLoader would start the game unmodded without saying so
        if (RefreshMelonLoaderStatus() == MelonLoaderStatus.NotInstalled)
        {
            SetupRequired = true;
            ReportError("StatusMelonLoaderLost");
            AppLog.Write("MelonLoader is not installed.", AppLogLevel.Error);
            return;
        }

        try
        {
            using var fileLock = _profileStore!.LockForLaunch(ActiveProfile!.Id);
            GameProcess = await GameLaunchService.Launch(game);
        }
        catch (Exception ex)
        {
            ReportError("StatusLaunchFailed", ex.Message);
            AppLog.Write($"Could not launch the game: {ex.Message}", AppLogLevel.Error);
        }
    }

    private void StopGame()
    {
        if (GameProcess is not { } process)
            return;

        try
        {
            if (process.HasExited)
            {
                GameProcess = null;
                return;
            }

            if (GameLocatorService.FindExecutable(GamePath) is not { } game || !GameProcessIdentity.Matches(process, game))
            {
                ReportError("StatusGameProcessUnverified");
                AppLog.Write("Game process verification failed.", AppLogLevel.Error);
                return;
            }

            process.Kill(entireProcessTree: OperatingSystem.IsWindows());
        }
        catch (Exception ex)
        {
            ReportError("StatusStopFailed", ex.Message);
            AppLog.Write($"Could not stop the game: {ex.Message}", AppLogLevel.Error);
        }
    }

    private void SearchGameProcessIfNull()
    {
        if (GameProcess is null && GameLocatorService.FindExecutable(GamePath) is { } game)
            GameProcess = GameLaunchService.DetectExisting(game);
    }
}
