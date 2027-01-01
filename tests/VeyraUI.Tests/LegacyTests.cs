using System.Text;
using VeyraUI.Core;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Shortcuts;


namespace VeyraUI.Tests;

public static class LegacyTests
{
    public static void Register()
    {

        void Test(string name, Action body) => VeyraUI.Tests.T.Add("legacy: " + name, body);
        void True(bool c, string msg = "assertion failed") { if (!c) throw new Exception(msg); }
        void Eq<T>(T expected, T actual, string what = "") { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>"); }

        // VDF strings escape backslashes (real Steam writes C:\\Games); a raw Windows path must be escaped before it is written into a fixture.
        string V(string p) => p.Replace("\\", "\\\\");
        string Temp() => Directory.CreateTempSubdirectory("dotest").FullName;

        Test("Vdf: nested, escapes, comments", () =>
        {
            var n = Vdf.Parse("// c\n\"a\" { \"path\" \"C:\\\\Games\\\\X\" \"q\" \"he said \\\"hi\\\"\" \"sub\" { \"k\" \"v\" } }");
            Eq(@"C:\Games\X", n["a"]!.GetString("path"));
            Eq("he said \"hi\"", n["a"]!.GetString("q"));
            Eq("v", n["a"]!["sub"]!.GetString("k"));
        });

        Test("Vdf: malformed input throws FormatException", () =>
        {
            try { Vdf.Parse("\"a\" { \"b\" "); throw new Exception("no exception"); }
            catch (FormatException) { }
        });

        Test("Steam: libraries (new+old format) and appmanifests", () =>
        {
            var root = Temp();
            var steam = Path.Combine(root, "Steam"); var lib2 = Path.Combine(root, "Lib2");
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            Directory.CreateDirectory(Path.Combine(lib2, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
                $"\"libraryfolders\"\n{{\n \"0\" {{ \"path\" \"{V(steam)}\" \"apps\" {{ \"730\" \"1\" }} }}\n \"1\" {{ \"path\" \"{V(lib2)}\" }}\n}}");
            File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_730.acf"),
                "\"AppState\" { \"appid\" \"730\" \"name\" \"Counter-Strike 2\" \"installdir\" \"CS2\" }");
            File.WriteAllText(Path.Combine(lib2, "steamapps", "appmanifest_570.acf"),
                "\"AppState\" { \"appid\" \"570\" \"name\" \"Dota 2\" \"installdir\" \"dota 2 beta\" }");
            File.WriteAllText(Path.Combine(lib2, "steamapps", "appmanifest_999.acf"), "garbage {{{");
            var games = SteamLocator.EnumerateGames(steam);
            Eq(2, games.Count, "game count");
            True(games.Any(g => g.Id == "570" && g.InstallDir == Path.Combine(lib2, "steamapps", "common", "dota 2 beta")));
            Eq(2, SteamLocator.GetLibraryPaths(steam).Count, "library count (deduped)");
        });

        Test("Steam: libraryfolders.vdf in the real on-disk format (escaped Windows paths) yields correct library paths", () =>
        {
            var steam = Temp();
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), """
                "libraryfolders"
                {
                    "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "730" "123" } }
                    "1" { "path" "D:\\SteamLibrary" }
                }
                """);
            var libs = SteamLocator.GetLibraryPaths(steam);
            Eq(3, libs.Count, "main + two libraries");
            True(libs.Contains(@"C:\Program Files (x86)\Steam") && libs.Contains(@"D:\SteamLibrary"), string.Join(" | ", libs));
        });

        Test("Epic: manifest parsing skips DLC and incomplete installs", () =>
        {
            var ok = EpicLocator.ParseManifest("{\"AppName\":\"Fortnite\",\"DisplayName\":\"Fortnite\",\"InstallLocation\":\"C:\\\\Epic\\\\Fortnite\",\"LaunchExecutable\":\"a.exe\"}");
            True(ok is { Id: "Fortnite", Platform: "Epic Games" });
            True(EpicLocator.ParseManifest("{\"AppName\":\"dlc1\",\"DisplayName\":\"DLC\",\"MainGameAppName\":\"Fortnite\"}") == null, "DLC");
            True(EpicLocator.ParseManifest("{\"AppName\":\"x\",\"DisplayName\":\"X\",\"bIsIncompleteInstall\":true}") == null, "incomplete");
        });

        Test("UrlFile: parse + steam/epic ids", () =>
        {
            var i = UrlFile.Parse("[InternetShortcut]\r\nURL=steam://rungameid/730\r\nIconFile=C:\\x\\a.ico\r\nIconIndex=2\r\n");
            Eq("steam://rungameid/730", i.Url); Eq(2, i.IconIndex);
            Eq("730", UrlFile.TryGetSteamAppId(i.Url));
            Eq("Salt", UrlFile.TryGetEpicAppName("com.epicgames.launcher://apps/ns%3Acat%3ASalt?action=launch&silent=true"));
            Eq(null, UrlFile.TryGetSteamAppId("https://store.steampowered.com/app/730"));
        });

        Test("PlatformHints: url schemes", () =>
        {
            Eq("Steam", PlatformHints.FromUrl("steam://rungameid/1"));
            Eq("Battle.net", PlatformHints.FromUrl("battlenet://Pro"));
            Eq(null, PlatformHints.FromUrl("https://example.com"));
        });

        Test("GameMatcher: url id and install-dir evidence", () =>
        {
            var games = new List<InstalledGame>
            {
                new("Steam", "730", "CS2", @"D:\SteamLibrary\steamapps\common\CS2"),
                new("Epic Games", "Salt", "Salt Game", @"E:\Epic\Salt"),
                new("GOG Galaxy", "1", "Witcher", @"E:\GOG\Witcher"),
            };
            Eq("CS2", GameMatcher.Match(null, "steam://rungameid/730", games)!.Game.Name);
            Eq("Salt Game", GameMatcher.Match(null, "com.epicgames.launcher://apps/a%3Ab%3ASalt?x=1", games)!.Game.Name);
            var byPath = GameMatcher.Match(@"e:/gog/witcher/bin/w.exe", null, games)!;
            Eq("Witcher", byPath.Game.Name); True(byPath.Confidence < 0.99);
            True(GameMatcher.Match(@"E:\GOG\WitcherOther\x.exe", null, games) == null, "prefix must respect folder boundary");
        });

        Test("DuplicateFinder: same target+args only", () =>
        {
            var items = new[]
            {
                new ShortcutIdentity("a.lnk", @"C:\Chrome\chrome.exe", "", @"C:\Chrome"),
                new ShortcutIdentity("b.lnk", @"c:\chrome\CHROME.exe", "  ", null),
                new ShortcutIdentity("c.lnk", @"C:\Chrome\chrome.exe", "--incognito", null),
                new ShortcutIdentity("d.lnk", @"C:\Other\x.exe", "", null),
            };
            var g = DuplicateFinder.Find(items);
            Eq(1, g.Count); Eq(2, g[0].Items.Count);
            True(!g[0].WorkingDirMatches, "workdir differs -> lower certainty flag");
        });

        Test("ICO: header, PNG signature, chunk CRCs, dimensions", () =>
        {
            var ico = TestIcon.BuildIco((255, 120, 0), (255, 200, 0));
            Eq(0, ico[0] | ico[1]); Eq(1, ico[2]); Eq(IcoWriter.StandardSizes.Length, ico[4]);
            for (var i = 0; i < ico[4]; i++)
            {
                var e = 6 + 16 * i;
                var size = ico[e] == 0 ? 256 : ico[e];
                var len = BitConverter.ToInt32(ico, e + 8);
                var off = BitConverter.ToInt32(ico, e + 12);
                True(ico[off] == 0x89 && ico[off + 1] == 'P', "PNG signature");
                var p = off + 8; var sawIend = false;
                while (p < off + len)
                {
                    var clen = (ico[p] << 24) | (ico[p + 1] << 16) | (ico[p + 2] << 8) | ico[p + 3];
                    var type = Encoding.ASCII.GetString(ico, p + 4, 4);
                    var crcStored = (uint)((ico[p + 8 + clen] << 24) | (ico[p + 9 + clen] << 16) | (ico[p + 10 + clen] << 8) | ico[p + 11 + clen]);
                    Eq(crcStored, PngWriter.Crc32(ico.AsSpan(p + 4, 4 + clen)), "crc of " + type);
                    if (type == "IHDR") Eq(size, (ico[p + 8] << 24) | (ico[p + 9] << 16) | (ico[p + 10] << 8) | ico[p + 11], "width");
                    if (type == "IEND") sawIend = true;
                    p += 12 + clen;
                }
                True(sawIend && p == off + len, "chunk stream ends exactly at image end");
            }
        });

        Test("SafeMover: move, hash verify, create dirs, undo removes only created dirs", () =>
        {
            var root = Temp(); var desk = Path.Combine(root, "Desktop"); Directory.CreateDirectory(desk);
            var f = Path.Combine(desk, "Game.lnk"); File.WriteAllBytes(f, [1, 2, 3, 4, 5]);
            var stamp = File.GetLastWriteTimeUtc(f);
            var m = new SafeMover(Path.Combine(root, "journal"));
            var dst = Path.Combine(desk, "OYUNLAR", "Steam", "Game.lnk");
            var b = m.Execute([(f, dst)], "t");
            Eq(1, b.Count(EntryState.Done)); True(!File.Exists(f) && File.Exists(dst));
            Eq(stamp, File.GetLastWriteTimeUtc(dst), "timestamp preserved");
            var u = m.Undo(b.Id);
            Eq(1, u.Count(EntryState.RolledBack)); True(File.Exists(f) && !File.Exists(dst));
            True(!Directory.Exists(Path.Combine(desk, "OYUNLAR")), "created dirs cleaned");
        });

        Test("SafeMover: never overwrites; pre-existing dir is kept on undo", () =>
        {
            var root = Temp(); var desk = Path.Combine(root, "D"); var dest = Path.Combine(desk, "Folder");
            Directory.CreateDirectory(dest);
            var f = Path.Combine(desk, "A.lnk"); File.WriteAllText(f, "new");
            File.WriteAllText(Path.Combine(dest, "A.lnk"), "existing");
            var m = new SafeMover(Path.Combine(root, "j"));
            var b = m.Execute([(f, Path.Combine(dest, "A.lnk"))]);
            Eq(1, b.Count(EntryState.Failed));
            Eq("existing", File.ReadAllText(Path.Combine(dest, "A.lnk")));
            Eq("new", File.ReadAllText(f));
            var g = Path.Combine(desk, "B.lnk"); File.WriteAllText(g, "b");
            var b2 = m.Execute([(g, Path.Combine(dest, "B.lnk"))]);
            m.Undo(b2.Id);
            True(Directory.Exists(dest), "pre-existing folder must survive undo");
        });

        Test("SafeMover: undo refuses to overwrite a re-created original", () =>
        {
            var root = Temp(); var f = Path.Combine(root, "x.lnk"); File.WriteAllText(f, "1");
            var m = new SafeMover(Path.Combine(root, "j"));
            var b = m.Execute([(f, Path.Combine(root, "Sub", "x.lnk"))]);
            File.WriteAllText(f, "someone put a new file here");
            var u = m.Undo(b.Id);
            Eq(1, u.Count(EntryState.Failed));
            Eq("someone put a new file here", File.ReadAllText(f));
            True(File.Exists(Path.Combine(root, "Sub", "x.lnk")));
        });

        Test("SafeMover: missing source is skipped, rest of batch continues", () =>
        {
            var root = Temp(); var a = Path.Combine(root, "a.lnk"); File.WriteAllText(a, "a");
            var m = new SafeMover(Path.Combine(root, "j"));
            var b = m.Execute([(Path.Combine(root, "nope.lnk"), Path.Combine(root, "S", "nope.lnk")), (a, Path.Combine(root, "S", "a.lnk"))]);
            Eq(1, b.Count(EntryState.Skipped)); Eq(1, b.Count(EntryState.Done));
        });

        Test("SafeMover: crash recovery resolves Pending entries from real file state", () =>
        {
            var root = Temp(); var jd = Path.Combine(root, "j");
            var movedSrc = Path.Combine(root, "moved.lnk"); var movedDst = Path.Combine(root, "S", "moved.lnk");
            var notMoved = Path.Combine(root, "stay.lnk");
            Directory.CreateDirectory(Path.Combine(root, "S"));
            File.WriteAllText(movedDst, "m"); File.WriteAllText(notMoved, "s");
            var hash = SafeMover.HashFile(movedDst);
            var crashed = new JournalBatch
            {
                Completed = false,
                Entries =
                {
                    new JournalEntry { Source = movedSrc, Destination = movedDst, Sha256 = hash },
                    new JournalEntry { Source = notMoved, Destination = Path.Combine(root, "S", "stay.lnk"), Sha256 = "X" },
                }
            };
            Directory.CreateDirectory(jd);
            File.WriteAllText(Path.Combine(jd, $"batch-{crashed.Id:N}.json"),
                System.Text.Json.JsonSerializer.Serialize(crashed, new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
            var rec = new SafeMover(jd).RecoverIncomplete();
            Eq(1, rec.Count);
            Eq(EntryState.Done, rec[0].Entries[0].State); Eq(EntryState.Skipped, rec[0].Entries[1].State);
            Eq(0, new SafeMover(jd).RecoverIncomplete().Count, "second recovery is a no-op");
        });


    }
}
