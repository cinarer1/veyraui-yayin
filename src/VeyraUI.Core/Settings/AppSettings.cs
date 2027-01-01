using System.Text.Json;
using System.Text.Json.Serialization;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Settings;

public enum ThemeMode { System, Dark, Light, Aurora }
public enum FolderIconStyle { BadgeOnFolder, LogoOnly }

/// <summary>User preferences. Missing JSON fields fall back to these defaults, unknown fields are ignored (forward/backward compatible).</summary>
public sealed record AppSettings
{
    public int SchemaVersion { get; init; } = 1;
    public ThemeMode Theme { get; init; } = ThemeMode.System;
    /// <summary>"auto", "tr" or "en".</summary>
    public string Language { get; init; } = "auto";
    public bool StartWithWindows { get; init; }
    public bool BackgroundWatch { get; init; }
    public bool NotificationsEnabled { get; init; } = true;
    public int ScanIntervalMinutes { get; init; } = 30;
    /// <summary>Default true: new shortcuts are only suggested, never moved without a confirmation.</summary>
    public bool AskBeforeMoving { get; init; } = true;
    public FolderIconStyle FolderIconStyle { get; init; } = FolderIconStyle.BadgeOnFolder;
    public bool SuggestDemoFolder { get; init; } = true;
    public bool FirstRunCompleted { get; init; }
    /// <summary>Look for a new version at start and once a day. Nothing is downloaded without a click.</summary>
    public bool CheckForUpdates { get; init; } = true;
}

public sealed class SettingsService(IStore store)
{
    private const string Key = "app.settings";
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettings Load()
    {
        var raw = store.Settings.Get(Key);
        if (string.IsNullOrWhiteSpace(raw)) return new AppSettings();
        try { return Sanitize(JsonSerializer.Deserialize<AppSettings>(raw, Json) ?? new AppSettings()); }
        catch (JsonException) { return new AppSettings(); }
    }

    public void Save(AppSettings s) => store.Settings.Set(Key, JsonSerializer.Serialize(Sanitize(s), Json));

    private static AppSettings Sanitize(AppSettings s) => s with
    {
        ScanIntervalMinutes = Math.Clamp(s.ScanIntervalMinutes, 5, 24 * 60),
        Language = s.Language is "tr" or "en" ? s.Language : "auto",
    };
}
