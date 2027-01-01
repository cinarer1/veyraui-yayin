using VeyraUI.Core.Launchers;
using Microsoft.Win32;

namespace VeyraUI.Probe;

public sealed record LauncherReport(string Platform, bool LauncherFound, string? Detail, IReadOnlyList<InstalledGame> Games);

public static class LauncherDiscovery
{
    public static List<LauncherReport> Discover()
    {
        var list = new List<LauncherReport>();
        list.Add(Safe("Steam", Steam));
        list.Add(Safe("Epic Games", Epic));
        list.Add(Safe("GOG Galaxy", Gog));
        list.Add(Safe("Ubisoft Connect", Ubisoft));
        return list;
    }

    public static List<InstalledGame> AllGames() => Discover().SelectMany(l => l.Games).ToList();

    private static LauncherReport Safe(string name, Func<LauncherReport> f)
    {
        try { return f(); }
        catch (Exception e) { return new LauncherReport(name, false, "Hata: " + e.Message, []); }
    }

    private static string? ReadStr(RegistryHive hive, RegistryView view, string sub, string value)
    {
        using var b = RegistryKey.OpenBaseKey(hive, view);
        using var k = b.OpenSubKey(sub);
        return k?.GetValue(value) as string;
    }

    private static LauncherReport Steam()
    {
        var p = ReadStr(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath")
                ?? ReadStr(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
        if (p == null) return new("Steam", false, "Kayıt defterinde Steam yolu bulunamadı.", []);
        p = p.Replace('/', '\\');
        var games = SteamLocator.EnumerateGames(p);
        return new("Steam", Directory.Exists(p), p, games);
    }

    private static LauncherReport Epic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return new("Epic Games", false, "Manifest klasörü yok: " + dir, []);
        return new("Epic Games", true, dir, EpicLocator.EnumerateGames(dir));
    }

    private static LauncherReport Gog()
    {
        var games = new List<InstalledGame>();
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = b.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (root == null) return new("GOG Galaxy", false, "GOG kayıtları bulunamadı.", games);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            var name = k?.GetValue("gameName") as string;
            if (name == null) continue;
            games.Add(new("GOG Galaxy", id, name, k!.GetValue("path") as string, k.GetValue("exe") as string));
        }
        return new("GOG Galaxy", true, @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games", games);
    }

    private static LauncherReport Ubisoft()
    {
        var games = new List<InstalledGame>();
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = b.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
        if (root == null) return new("Ubisoft Connect", false, "Ubisoft kayıtları bulunamadı.", games);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            var dir = (k?.GetValue("InstallDir") as string)?.Replace('/', '\\');
            if (dir == null) continue;
            // Ubisoft's registry has no display name; use the folder name as a label for now.
            var label = Path.GetFileName(dir.TrimEnd('\\'));
            games.Add(new("Ubisoft Connect", id, label, dir));
        }
        return new("Ubisoft Connect", true, @"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", games);
    }
}
