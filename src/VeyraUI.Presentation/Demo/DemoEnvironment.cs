using VeyraUI.Core;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Presentation.Backend;

namespace VeyraUI.Presentation.Demo;

/// <summary>Test double for .lnk files: a ".lnk" is a text file "target|arguments|workingDir|iconPath".</summary>
public sealed class TextShortcutReader : IShortcutReader
{
    public ShortcutData ReadLnk(string path)
    {
        var parts = File.ReadAllText(path).Split('|');
        if (parts[0] == "CORRUPT") throw new InvalidDataException("not a valid shortcut");
        string? N(int i) => i < parts.Length && parts[i].Length > 0 ? parts[i] : null;
        return new ShortcutData(N(0), N(1), N(2), N(3), 0, null, true);
    }
}

internal sealed class DemoExeInfo : IExeInfoProvider
{
    private static readonly Dictionary<string, ExeFacts> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["photoshop.exe"] = new("Adobe Inc.", "Adobe Photoshop", null, "Adobe Inc.", true),
        ["winword.exe"] = new("Microsoft Corporation", "Microsoft Word", null, "Microsoft Corporation", true),
        ["chrome.exe"] = new("Google LLC", "Google Chrome", null, "Google LLC", true),
        ["chrome_proxy.exe"] = new("Google LLC", "Google Chrome", null, "Google LLC", true),
        ["code.exe"] = new("Microsoft Corporation", "Visual Studio Code", null, "Microsoft Corporation", true),
        ["spotify.exe"] = new("Spotify Ltd", "Spotify", null, "Spotify AB", true),
        ["update.exe"] = new("Discord Inc.", "Discord", null, "Discord Inc.", true),
        ["galaxyclient.exe"] = new("GOG.com", "GOG GALAXY", null, "GOG sp. z o.o.", true),
    };
    public ExeFacts? Read(string exePath) => Map.GetValueOrDefault(PathUtil.FileName(exePath));
}

internal sealed class DemoInstalled : IInstalledAppsSource
{
    public IReadOnlyList<InstalledApp> GetInstalledApps() =>
    [
        new("Blender 4.2", "Blender Foundation", "4.2", @"C:\Program Files\Blender Foundation\Blender 4.2", null),
        new("OBS Studio", "OBS Project", "30", @"C:\Program Files\obs-studio", null),
        new("7-Zip 24", "Igor Pavlov", "24", @"C:\Program Files\7-Zip", null),
    ];
}

internal sealed class DemoLaunchers : ILauncherSource
{
    public IReadOnlyList<LauncherReport> Discover(IReadOnlyList<InstalledApp> installed) =>
    [
        new("Steam", true, @"C:\Program Files (x86)\Steam", Enumerable.Range(1, 9).Select(i => new InstalledGame("Steam", i.ToString(), $"Steam game {i}", null)).ToList()),
        new("Epic Games", true, "launcher installed; games are recognised from their shortcuts", []),
        new("GOG Galaxy", true, "registry", [new InstalledGame("GOG Galaxy", "111", "Old Legends", @"C:\GOG Games\Old Legends")]),
        new("Ubisoft Connect", false, "not found", []), new("EA App", false, "presence only", []),
        new("Battle.net", false, "presence only", []), new("Riot Games", true, "presence only", []), new("Xbox", false, "presence only", []),
    ];
}

internal sealed class DemoIcons : IIconExtractor
{
    public RgbaImage? Extract(string path, int index = 0, int size = 256)
    {
        var h = path.GetHashCode(StringComparison.OrdinalIgnoreCase);
        (byte, byte, byte) C(int shift) => ((byte)(60 + ((h >> shift) & 0x7F)), (byte)(80 + ((h >> (shift + 7)) & 0x7F)), (byte)(120 + ((h >> (shift + 14)) & 0x7F)));
        return ImageLoader.Load(TestIcon.RenderPng(256, C(0), C(5)));
    }
}

internal sealed class FixedLocations(string user, string? shared) : IDesktopLocations
{
    public string UserDesktop { get; } = user;
    public string? SharedDesktop { get; } = shared;
}

/// <summary>A complete fake PC (desktop with ~30 shortcuts, launchers, installed programs) in a temp folder. Used by tests and by the UI screenshot mode.</summary>
public sealed class DemoEnvironment : IDisposable
{
    public string Root { get; }
    public string Desktop { get; }
    public string Public { get; }
    public VeyraUIBackend Backend { get; }

    private DemoEnvironment(string root, string desktop, string pub, VeyraUIBackend backend) { Root = root; Desktop = desktop; Public = pub; Backend = backend; }

    public static DemoEnvironment Create(string language = "en")
    {
        var root = Path.Combine(Path.GetTempPath(), "veyraui-demo-" + Guid.NewGuid().ToString("N")[..8]);
        var desktop = Path.Combine(root, "Desktop"); var pub = Path.Combine(root, "Public");
        Directory.CreateDirectory(desktop); Directory.CreateDirectory(pub);

        void Url(string name, string url, string? icon = null, string dir = "") =>
            File.WriteAllText(Path.Combine(dir.Length > 0 ? dir : desktop, name + ".url"), $"[InternetShortcut]\r\nURL={url}\r\n" + (icon != null ? $"IconFile={icon}\r\n" : ""));
        void Lnk(string name, string target, string args = "", string icon = "", string dir = "") =>
            File.WriteAllText(Path.Combine(dir.Length > 0 ? dir : desktop, name + ".lnk"), $"{target}|{args}||{icon}");

        string[] steam = ["Cyber Racers", "Farm Valley", "Pixel Quest", "Space Miner", "Deep Dive", "Castle Siege", "Cozy Cafe Demo", "Truck Life Demo", "Zombie Run Prologue"];
        for (var i = 0; i < steam.Length; i++) Url(steam[i], $"steam://rungameid/{i + 1}");
        Url("Rocket Arena", "com.epicgames.launcher://apps/a%3Ab%3Arocket?action=launch", @"C:\Program Files\Epic Games\RocketArena\arena.exe");
        Url("Dungeon Forge", "com.epicgames.launcher://apps/c%3Ad%3Aforge?action=launch", @"C:\Program Files\Epic Games\DungeonForge\forge.exe");
        Lnk("Old Legends", @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe", "/gameId=111 /command=runGame", @"C:\GOG Games\Old Legends\goggame-111.ico");
        Lnk("Steam", @"C:\Program Files (x86)\Steam\steam.exe"); Lnk("Epic Games Launcher", @"C:\Program Files (x86)\Epic Games\Launcher\EpicGamesLauncher.exe");
        Lnk("GOG GALAXY", @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe"); Lnk("Riot Client", @"C:\Riot Games\Riot Client\RiotClientServices.exe");
        Lnk("Adobe Photoshop 2025", @"C:\Program Files\Adobe\Adobe Photoshop 2025\Photoshop.exe"); Lnk("Word", @"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE");
        Lnk("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"); Lnk("Discord", @"C:\Users\demo\AppData\Local\Discord\Update.exe", "--processStart Discord.exe");
        Lnk("Spotify", @"C:\Users\demo\AppData\Roaming\Spotify\Spotify.exe"); Lnk("Visual Studio Code", @"C:\Users\demo\AppData\Local\Programs\Microsoft VS Code\Code.exe");
        Lnk("7-Zip File Manager", @"C:\Program Files\7-Zip\7zFM.exe"); Lnk("Blender", @"C:\Program Files\Blender Foundation\Blender 4.2\blender.exe");
        Lnk("OBS Studio", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe"); Lnk("Postman", @"C:\Users\demo\AppData\Local\Postman\Postman.exe");
        Lnk("Notion", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "--profile-directory=Default --app-id=abcdef");
        Lnk("My Tool", @"C:\Tools\mytool.exe"); Lnk("Old Backup Script", @"C:\Gone\old.exe");
        Lnk("AnyDesk", @"C:\Program Files (x86)\AnyDesk\AnyDesk.exe", dir: pub); Lnk("Adobe Acrobat Reader", @"C:\Program Files\Adobe\Reader\AcroRd32.exe", dir: pub);

        var paths = new VeyraUIPaths(Path.Combine(root, "Data"));
        var backend = VeyraUIBackend.Open(paths, new BackendProviders
        {
            Reader = new TextShortcutReader(), Installed = new DemoInstalled(), Launchers = new DemoLaunchers(), Desktop = new FixedLocations(desktop, pub),
            Exe = new DemoExeInfo(), Icons = new DemoIcons(), PathExists = p => !p.StartsWith(@"C:\Gone\", StringComparison.OrdinalIgnoreCase), SystemLanguage = () => language,
        });
        return new DemoEnvironment(root, desktop, pub, backend);
    }

    public void Dispose()
    {
        Backend.Dispose();
        try { SafeDelete.Tree(Root); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
