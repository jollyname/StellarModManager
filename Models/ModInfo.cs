using CommunityToolkit.Mvvm.ComponentModel;
using StellarModManager.Services;
using System.Collections.Generic; // Lists
using System.Text.Json.Serialization;

namespace StellarModManager.Models;

public class ModInfo : ObservableObject
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnPropertyChanged(nameof(DisplayVersion));
        }
    } = "";

    [JsonIgnore]
    public string DisplayVersion => string.IsNullOrWhiteSpace(Version) ? "Unknown" : Version;

    [JsonPropertyName("description")]
    public string Description
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            _localizedDescription = LocalizedMarkdown.Parse(value);
            OnPropertyChanged(nameof(DisplayDescription));
        }
    } = "";

    private LocalizedMarkdown? _localizedDescription;

    [JsonIgnore]
    public string DisplayDescription =>
        _localizedDescription?.Select(LocalizationService.Instance.CurrentLanguage) ?? Description;

    [JsonPropertyName("thumbnail")]
    public string Thumbnail { get; set; } = "";

    [JsonPropertyName("images")]
    public List<string> Images { get; set; } = [];

    // ids of other mods this one needs
    [JsonPropertyName("needs")]
    public List<string> Needs { get; set; } = [];

    // "ai-free", "ai-assisted", or "vibecoded"
    [JsonPropertyName("ai")]
    public string Ai { get; set; } = "";

    // "active" or "inactive"
    [JsonPropertyName("development")]
    public string Development { get; set; } = "";

    // TODO!!!
    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];
}
