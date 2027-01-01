using System.Text.RegularExpressions;

namespace VeyraUI.Core.Shortcuts;

public sealed record UrlFileInfo(string? Url, string? IconFile, int IconIndex);

public static partial class UrlFile
{
    public static UrlFileInfo Parse(string text)
    {
        string? url = null, icon = null;
        var idx = 0;
        var inSection = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';')) continue;
            if (line.StartsWith('['))
            {
                inSection = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (key.Equals("URL", StringComparison.OrdinalIgnoreCase)) url = val;
            else if (key.Equals("IconFile", StringComparison.OrdinalIgnoreCase)) icon = val;
            else if (key.Equals("IconIndex", StringComparison.OrdinalIgnoreCase)) int.TryParse(val, out idx);
        }
        return new UrlFileInfo(url, icon, idx);
    }

    [GeneratedRegex(@"^steam://(?:rungameid|run|launch)/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SteamRx();

    public static string? TryGetSteamAppId(string? url)
    {
        if (url == null) return null;
        var m = SteamRx().Match(url);
        return m.Success ? m.Groups[1].Value : null;
    }

    private const string EpicPrefix = "com.epicgames.launcher://apps/";

    /// <summary>Epic URLs look like com.epicgames.launcher://apps/ns%3Acatalog%3AAppName?action=launch&amp;silent=true</summary>
    public static string? TryGetEpicAppName(string? url)
    {
        if (url == null || !url.StartsWith(EpicPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = url[EpicPrefix.Length..];
        var q = rest.IndexOf('?');
        if (q >= 0) rest = rest[..q];
        rest = Uri.UnescapeDataString(rest);
        var parts = rest.Split(':');
        return parts[^1].Length > 0 ? parts[^1] : null;
    }
}
