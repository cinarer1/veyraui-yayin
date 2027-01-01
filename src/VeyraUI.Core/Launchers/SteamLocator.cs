namespace VeyraUI.Core.Launchers;

public static class SteamLocator
{
    public static IReadOnlyList<string> GetLibraryPaths(string steamPath)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            var full = p.TrimEnd('\\', '/');
            if (seen.Add(full)) result.Add(full);
        }

        Add(steamPath);
        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var root = Vdf.Parse(File.ReadAllText(vdfPath));
                var folders = root["libraryfolders"] ?? root;
                foreach (var (key, node) in folders.Children)
                {
                    if (!key.All(char.IsDigit)) continue;
                    // New format: "0" { "path" "..." }  — old format: "1" "D:\\Lib"
                    Add(node.GetString("path") ?? node.Value);
                }
            }
            catch (FormatException) { /* corrupt file: fall back to the main library only */ }
        }
        return result;
    }

    public static IReadOnlyList<InstalledGame> EnumerateGames(string steamPath)
    {
        var games = new List<InstalledGame>();
        foreach (var lib in GetLibraryPaths(steamPath))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var state = Vdf.Parse(File.ReadAllText(acf))["AppState"];
                    var id = state?.GetString("appid");
                    var name = state?.GetString("name");
                    var dir = state?.GetString("installdir");
                    if (id == null || name == null) continue;
                    var installDir = string.IsNullOrEmpty(dir) ? null : Path.Combine(apps, "common", dir);
                    games.Add(new InstalledGame("Steam", id, name, installDir));
                }
                catch (Exception e) when (e is FormatException or IOException) { }
            }
        }
        return games;
    }
}
