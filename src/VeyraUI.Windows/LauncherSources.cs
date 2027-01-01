using VeyraUI.Core.Launchers;
using VeyraUI.Core.Recognition;
using Microsoft.Win32;

namespace VeyraUI.Windows;

/// <summary>
/// Asks each game launcher what it has installed. Steam, Epic, GOG and Ubisoft keep readable records.
/// For EA App, Battle.net, Riot and Xbox only the launcher's presence is checked here; their games are recognised by rule-pack rules instead.
/// </summary>
public sealed class WindowsLauncherSource : ILauncherSource
{
    public IReadOnlyList<LauncherReport> Discover(IReadOnlyList<InstalledApp> installed) => LauncherSources.Discover(installed);
}

public static class LauncherSources
{
    public static IReadOnlyList<LauncherReport> Discover(IReadOnlyList<InstalledApp>? installed = null)
    {
        installed ??= new InstalledAppsRegistry().GetInstalledApps();
        bool Has(params string[] names) => installed.Any(a => names.Any(n => a.Name.Contains(n, StringComparison.OrdinalIgnoreCase)));
        return new[]
        {
            Safe("Steam", Steam),
            Safe("Epic Games", () => Epic(Has("Epic Games Launcher"))),
            Safe("GOG Galaxy", Gog),
            Safe("Ubisoft Connect", Ubisoft),
            new LauncherReport("EA App", Has("EA app", "EA Desktop"), "presence only", []),
            new LauncherReport("Battle.net", Has("Battle.net"), "presence only", []),
            new LauncherReport("Riot Games", Has("Riot Client", "VALORANT", "League of Legends"), "presence only", []),
            new LauncherReport("Xbox", Has("Xbox"), "presence only", []),
        };
    }

    public static IReadOnlyList<InstalledGame> AllGames(IReadOnlyList<LauncherReport> reports) => reports.SelectMany(r => r.Games).ToList();

    private static LauncherReport Safe(string name, Func<LauncherReport> f)
    {
        try { return f(); }
        catch (Exception e) { return new LauncherReport(name, false, "error: " + e.Message, []); }
    }

    private static string? Reg(RegistryHive hive, RegistryView view, string sub, string value)
    {
        using var b = RegistryKey.OpenBaseKey(hive, view);
        using var k = b.OpenSubKey(sub);
        return k?.GetValue(value) as string;
    }

    private static LauncherReport Steam()
    {
        var p = Reg(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath")
                ?? Reg(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
        if (p == null) return new("Steam", false, "no Steam path in the registry", []);
        p = p.Replace('/', '\\');
        return new("Steam", Directory.Exists(p), p, SteamLocator.EnumerateGames(p));
    }

    private static LauncherReport Epic(bool launcherListedAsInstalled)
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var games = new List<InstalledGame>();
        var details = new List<string>();

        var manifests = Path.Combine(common, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (Directory.Exists(manifests)) { games.AddRange(EpicLocator.EnumerateGames(manifests)); details.Add("manifests"); }

        var dat = Path.Combine(common, "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
        if (File.Exists(dat))
        {
            try { foreach (var g in EpicLocator.ParseLauncherInstalled(File.ReadAllText(dat))) if (!games.Any(x => x.Id == g.Id)) games.Add(g); details.Add("LauncherInstalled.dat"); }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException) { }
        }

        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic Games", "Launcher");
        var found = details.Count > 0 || launcherListedAsInstalled || Directory.Exists(exe);
        return new("Epic Games", found, found ? (details.Count > 0 ? string.Join(" + ", details) : "launcher installed; no game records found (games are recognised from their shortcuts)") : "not found", games);
    }

    private static LauncherReport Gog()
    {
        var games = new List<InstalledGame>();
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = b.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (root == null) return new("GOG Galaxy", false, "no GOG records", games);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k?.GetValue("gameName") is not string name) continue;
            games.Add(new("GOG Galaxy", id, name, k.GetValue("path") as string, k.GetValue("exe") as string));
        }
        return new("GOG Galaxy", true, @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games", games);
    }

    private static LauncherReport Ubisoft()
    {
        var games = new List<InstalledGame>();
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = b.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
        if (root == null) return new("Ubisoft Connect", false, "no Ubisoft records", games);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            var dir = (k?.GetValue("InstallDir") as string)?.Replace('/', '\\');
            if (dir == null) continue;
            games.Add(new("Ubisoft Connect", id, Path.GetFileName(dir.TrimEnd('\\')), dir));
        }
        return new("Ubisoft Connect", true, @"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", games);
    }
}
