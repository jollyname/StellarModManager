using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StellarModManager.Models;
using StellarModManager.Services;
using System;

namespace StellarModManager.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string GamePath { get; set; } = "No game selected";

    [ObservableProperty]
    public partial string MelonLoaderStatusText { get; set; } = "";

    // Result of the last mod operation, shown in an info bar
    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial bool IsStatusError { get; set; }

    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _checkProcessTimer = new() { Interval = TimeSpan.FromSeconds(10) }; // Not sure what the ideal value here would be

    private readonly SettingsService _settingsService = new();

    internal MainWindowViewModel(ModRepositoryService repository)
    {
        _repositoryService = repository;
        BrowseCategories =
        [
            new("part", "BrowseCategoryPart", ReloadBrowseResults),
            new("logistics", "BrowseCategoryLogistics", ReloadBrowseResults),
            new("power", "BrowseCategoryPower", ReloadBrowseResults),
            new("propulsion", "BrowseCategoryPropulsion", ReloadBrowseResults),
            new("utility", "BrowseCategoryUtility", ReloadBrowseResults),
            new("environment", "BrowseCategoryEnvironment", ReloadBrowseResults),
            new("library", "NavLibrary", ReloadBrowseResults),
            new("optimization", "BrowseCategoryOptimization", ReloadBrowseResults)
        ];
        LibraryMods.CollectionChanged += (_, _) => OnPropertyChanged(nameof(LibraryShortcutText));
        PropertyChanged += (_, change) =>
        {
            if (_pendingReleaseLink.HasValue && change.PropertyName is
                nameof(SetupRequired) or nameof(AreModActionsBlocked) or nameof(IsUpdatePanelOpen) or
                nameof(IsDirectInstallOpen) or nameof(ActiveProfile))
            {
                Dispatcher.UIThread.Post(ShowPendingInstallLink);
            }
        };
    }

    public MainWindowViewModel() : this(new ModRepositoryService())
    {
        LoadAvailableThemes();
        LoadAvailableLanguages();

        var appSettings = _settingsService.LoadAppSettings();
        _loadingSettings = true;
        SelectedTheme = appSettings.Theme;
        SelectedLanguage = appSettings.Language;
        ConfirmBeforeRemove = appSettings.ConfirmBeforeRemove;
        AutoDeployDependencies = appSettings.AutoDeployDependencies;
        AutoCheckForModUpdates = appSettings.AutoCheckForModUpdates;
        AutoCheckForAppUpdates = appSettings.AutoCheckForAppUpdates;
        HideMelonLoaderConsole = appSettings.HideMelonLoaderConsole;
        SortIndex = appSettings.CatalogSort ?? (appSettings.ModSort == 2 ? 1 : 0);
        BrowseType = appSettings.CatalogType == "plugin" ? SubmissionType.Plugin : SubmissionType.Mod;
        IsCompactView = appSettings.CompactModList;
        _loadingSettings = false;

        _themeService.ApplyTheme(_themeService.LoadTheme(SelectedTheme));

        if (!LocalizationService.Instance.TrySetLanguage(SelectedLanguage, out string usedLanguage))
        {
            SelectedLanguage = appSettings.Language = usedLanguage;
            _settingsService.SaveAppSettings(appSettings);
        }

        _statusTimer.Tick += (_, _) => DismissStatus();

        // Rebuild the dependency tooltips when the language changes
        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            UpdateMelonLoaderStatusText();
            OnPropertyChanged(nameof(InstallMelonLoaderText));
            foreach (var mod in OnlineMods)
                mod.RefreshLocalizedText();
            foreach (var installed in AvailableModUpdates)
            {
                if (installed.Online is { Changelog.Count: > 0 } online)
                    _ = LoadUpdateNotesAsync(installed, online);
            }
            OnPropertyChanged(nameof(DetailsDescription));
            RefreshDependencyStatuses();
            OnPropertyChanged(nameof(BrowsePageStatus));
            OnPropertyChanged(nameof(LibraryShortcutText));
            OnPropertyChanged(nameof(DiscussionScore));
            OnPropertyChanged(nameof(DiscussionComposerLabel));
            OnPropertyChanged(nameof(DiscussionPostLabel));
            OnPropertyChanged(nameof(DiscussionRatings));
        };

        _updateCheckTimer.Tick += async (_, _) => await RefreshMods();

        var profile = _settingsService.LoadGameProfile();

        if (profile is not null && ResolveGameFolder(profile.GamePath))
        {
            SetupRequired = false;
            SyncMelonLoaderConsoleSetting();
            OpenGameProfiles(profile.GamePath, profile.GamePath);
            _ = RefreshMods();
        }

        ApplyAutoCheckTimerState();

        if (appSettings.AutoCheckForAppUpdates)
        {
            _ = CheckForAppUpdates();
        }


        _checkProcessTimer.Start();
        _checkProcessTimer.Tick += (_, _) => SearchGameProcessIfNull();
        SearchGameProcessIfNull();
        _ = RestoreSteamSessionAsync();

    }

    // Successes fade out on their own; errors stay until dismissed
    private void ReportSuccess(string key, params object[] args) => ShowStatus(LocalizationService.Instance.Format(key, args), false);

    private void ReportError(string key, params object[] args) => ShowStatus(LocalizationService.Instance.Format(key, args), true);

    private void ShowStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;

        _statusTimer.Stop();
        if (!isError)
            _statusTimer.Start();
    }

    [RelayCommand]
    private void DismissStatus()
    {
        _statusTimer.Stop();
        StatusMessage = null;
    }
}
