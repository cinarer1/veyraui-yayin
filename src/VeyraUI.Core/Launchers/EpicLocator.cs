using System.Text.Json;

namespace VeyraUI.Core.Launchers;

public static class EpicLocator
{
    /// <summary>Parses one Epic *.item manifest. Returns null for DLC / incomplete installs / unreadable files.</summary>
    public static InstalledGame? ParseManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var appName = S("AppName");
        var display = S("DisplayName");
        if (string.IsNullOrEmpty(appName) || string.IsNullOrEmpty(display)) return null;

        var main = S("MainGameAppName");
        if (!string.IsNullOrEmpty(main) && !string.Equals(main, appName, StringComparison.OrdinalIgnoreCase)) return null; // DLC

        if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;

        var loc = S("InstallLocation");
        var exe = S("LaunchExecutable");
        return new InstalledGame("Epic Games", appName, display, string.IsNullOrEmpty(loc) ? null : loc, exe);
    }

    public static IReadOnlyList<InstalledGame> EnumerateGames(string manifestsDir)
    {
        var list = new List<InstalledGame>();
        if (!Directory.Exists(manifestsDir)) return list;
        foreach (var f in Directory.EnumerateFiles(manifestsDir, "*.item"))
        {
            try { var g = ParseManifest(File.ReadAllText(f)); if (g != null) list.Add(g); }
            catch (Exception e) when (e is JsonException or IOException) { }
        }
        return list;
    }

    /// <summary>
    /// Parses ProgramData\Epic\UnrealEngineLauncher\LauncherInstalled.dat ({"InstallationList":[{InstallLocation, ArtifactId, AppName...}]}).
    /// The file has no display name, so the install folder's name is used as a label.
    /// </summary>
    public static IReadOnlyList<InstalledGame> ParseLauncherInstalled(string json)
    {
        var list = new List<InstalledGame>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("InstallationList", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            string? S(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var loc = S("InstallLocation");
            var id = S("ArtifactId") ?? S("AppName");
            if (string.IsNullOrEmpty(loc) || string.IsNullOrEmpty(id)) continue;
            var label = PathUtil.FileName(loc.TrimEnd('\\', '/'));
            list.Add(new InstalledGame("Epic Games", id, string.IsNullOrEmpty(label) ? id : label, loc));
        }
        return list;
    }

    /// <summary>
    /// Epic leaves a ".egstore" folder in every game's install folder. If it holds a *.mancpn file with an AppName,
    /// the folder is an Epic game, whether or not the Epic launcher's own records survived. Format is read tolerantly.
    /// </summary>
    public static InstalledGame? TryReadEgStore(string installDir)
    {
        string egstore;
        try
        {
            egstore = Path.Combine(installDir, ".egstore");
            if (!Directory.Exists(egstore)) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }

        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(egstore, "*.mancpn").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }

        foreach (var f in files)   // one damaged file must not hide the others
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (!string.Equals(prop.Name, "AppName", StringComparison.OrdinalIgnoreCase)) continue;
                    var id = prop.Value.GetString();
                    if (string.IsNullOrEmpty(id)) continue;
                    var label = PathUtil.FileName(installDir.TrimEnd('\\', '/'));
                    return new InstalledGame("Epic Games", id, string.IsNullOrEmpty(label) ? id : label, installDir);
                }
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        return null;
    }
}
