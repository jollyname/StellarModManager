using System;
using System.ComponentModel;
using StellarModManager.Services;

namespace StellarModManager.Models;

#pragma warning disable IDE1006 // Naming Styles

public record UpdateInfo(Version Version, GitHubAsset[] Assets, string ReleaseNotes, string ReleaseUrl);
public record GitHubRelease(string tag_name, GitHubAsset[] assets, string body, DateTime? published_at, string html_url);
public record GitHubAsset(string name, string browser_download_url, long size, long download_count);
public record ChangelogEntry(Guid ReleaseId, string Version, string Notes) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsNewest { get; init; }
    public bool Prerelease { get; init; }
    public string DisplayNotes =>
        LocalizedMarkdown.Parse(Notes)?.Select(LocalizationService.Instance.CurrentLanguage) ?? Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(DisplayNotes);

    internal void RefreshLocalizedText()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayNotes)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNotes)));
    }

    public OnlineModInfo? Installation { get; init; }
    public System.Collections.Generic.List<ReleaseDependencyInfo> Dependencies { get; init; } = [];
    public bool HasDependencies => Dependencies.Count > 0;
}

public record ReleaseDependencyInfo(Guid Uuid, string Name, bool IsHard);

#pragma warning restore IDE1006 // Naming Styles
