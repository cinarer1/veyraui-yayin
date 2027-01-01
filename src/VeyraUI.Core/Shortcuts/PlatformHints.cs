namespace VeyraUI.Core.Shortcuts;

public static class PlatformHints
{
    private static readonly (string Prefix, string Platform)[] Map =
    {
        ("steam://", "Steam"),
        ("com.epicgames.launcher://", "Epic Games"),
        ("uplay://", "Ubisoft Connect"),
        ("ubisoft-connect://", "Ubisoft Connect"),
        ("origin2://", "EA App"),
        ("origin://", "EA App"),
        ("eadesktop://", "EA App"),
        ("battlenet://", "Battle.net"),
        ("goggalaxy://", "GOG Galaxy"),
        ("ms-xbl-", "Xbox"),
    };

    public static string? FromUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        foreach (var (prefix, platform) in Map)
            if (url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return platform;
        return null;
    }
}
