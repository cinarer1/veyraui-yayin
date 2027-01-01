using System.Diagnostics;
using VeyraUI.Core;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Model;
using VeyraUI.Core.Privacy;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Core.Text;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class RecognitionTests
{
    public static readonly RulePack Builtin = RulePackLoader.LoadBuiltin();
    public static RecognitionEngine Engine(string lang = "tr", IEnumerable<ResolvedUserRule>? user = null) => new(Builtin, user, lang);

    public static ShortcutFacts F(string fileName, string? target = null, string? args = null, string? url = null, string? icon = null,
        ExeFacts? exe = null, InstalledMatch? inst = null, GameMatch? game = null)
    {
        var kind = url != null ? ShortcutKind.Url : ShortcutKind.Lnk;
        var fp = ShortcutFingerprint.Compute(kind, target, args, url, fileName, icon);
        return new ShortcutFacts(fileName, kind, target, args, null, icon, url, fp, exe, inst, game);
    }

    public static ScannedShortcut Scanned(string fileName, string? target = null, string? args = null, string? url = null, string? icon = null, bool missing = false)
    {
        var kind = url != null ? ShortcutKind.Url : ShortcutKind.Lnk;
        return new ScannedShortcut(@"C:\Desk\" + fileName, fileName, kind, ShortcutLocations.UserDesktop, false, target, args, null, icon, 0, url,
            ShortcutFingerprint.Compute(kind, target, args, url, fileName, icon), missing, target == null && kind == ShortcutKind.Lnk);
    }

    private static Classification C(ShortcutFacts f, string lang = "tr") => Engine(lang).Classify(f);

    public static void Register()
    {
        // ---------------- rule pack ----------------
        Add("pack: built-in pack loads, validates and is reasonably large", () =>
        {
            Eq(0, RulePackLoader.Validate(Builtin).Count, string.Join("; ", RulePackLoader.Validate(Builtin).Take(3)));
            True(Builtin.Publishers.Count >= 60 && Builtin.Apps.Count >= 100 && Builtin.Platforms.Count == 8, $"{Builtin.Publishers.Count}/{Builtin.Apps.Count}/{Builtin.Platforms.Count}");
            True(Builtin.Categories.All(c => c.Names.ContainsKey("tr") && c.Names.ContainsKey("en")), "every category has tr+en names");
        });

        Add("pack: every platform and app from the agreed list exists", () =>
        {
            var names = Builtin.Apps.Select(a => Names.Fold(a.Name)).ToHashSet();
            foreach (var n in new[] { "Adobe Photoshop", "Adobe Premiere Pro", "Microsoft Word", "Visual Studio Code", "Google Chrome", "Mozilla Firefox", "Opera GX", "Blender", "Discord", "Spotify", "7-Zip", "Logitech G HUB", "NVIDIA App", "Steam", "GOG Galaxy" })
                True(names.Contains(Names.Fold(n)), "missing app: " + n);
            foreach (var p in new[] { "Steam", "Epic Games", "Ubisoft Connect", "EA App", "Riot Games", "Xbox", "Battle.net", "GOG Galaxy" })
                True(Builtin.Platforms.Any(x => x.Name == p), "missing platform: " + p);
        });

        Add("pack: validator reports every kind of mistake", () =>
        {
            var bad = RulePackLoader.Parse("""
                { "schemaVersion": 9, "packId": "", "version": "1",
                  "publishers": [ {"id":"a","name":"A"}, {"id":"a","name":"A2"} ],
                  "platforms": [ {"id":"p","name":"P","publisherId":"ghost"} ],
                  "categories": [ {"id":"c","names":{}} ],
                  "apps": [ {"id":"x","name":"X","kind":"weird","publisherId":"nope","rules":[
                       {"weight":0,"all":[{"field":"exeName","op":"equals","value":"a.exe"}]},
                       {"weight":1.5,"all":[{"field":"exeName","op":"equals","value":"a.exe"}]},
                       {"weight":0.5,"all":[]},
                       {"weight":0.5,"all":[{"field":"nothing","op":"equals","value":"a"}]},
                       {"weight":0.5,"all":[{"field":"exeName","op":"like","value":"a"}]},
                       {"weight":0.5,"all":[{"field":"exeName","op":"regex","value":"(unclosed"}]},
                       {"weight":0.5,"all":[{"field":"exeName","op":"equals","value":""}]} ] } ] }
                """);
            var errors = RulePackLoader.Validate(bad);
            foreach (var needle in new[] { "schemaVersion", "packId", "Duplicate publisher", "unknown publisher 'ghost'", "needs names", "unknown kind", "weight", "at least one condition", "unknown field", "unknown op", "bad regex", "empty value" })
                True(errors.Any(e => e.Contains(needle, StringComparison.OrdinalIgnoreCase)), "expected an error containing: " + needle + "\n" + string.Join("\n", errors));
        });

        Add("pack: JSON with comments and trailing commas parses; broken JSON becomes a PackException", () =>
        {
            var p = RulePackLoader.Parse("{ // note\n \"schemaVersion\": 1, \"packId\": \"x\", \"version\": \"1\", \"publishers\": [ {\"id\":\"a\",\"name\":\"A\",}, ], }");
            Eq(1, p.Publishers.Count);
            Throws<PackException>(() => RulePackLoader.LoadValidated("{ not json"));
            Throws<PackException>(() => RulePackLoader.LoadValidated("[]"));
        });

        Add("pack: layers merge by id, later layer wins, new entries are added", () =>
        {
            var a = RulePackLoader.Parse("""{"packId":"a","version":"1","publishers":[{"id":"p","name":"Old"}],"apps":[{"id":"x","name":"Old app"}]}""");
            var b = RulePackLoader.Parse("""{"packId":"b","version":"2","publishers":[{"id":"p","name":"New"},{"id":"q","name":"Q"}],"apps":[{"id":"x","name":"New app"}]}""");
            var m = RulePackLoader.Merge(a, b);
            Eq(2, m.Publishers.Count); Eq("New", m.Publishers.Single(x => x.Id == "p").Name); Eq("New app", m.Apps.Single().Name);
        });

        Add("pack: company names are compared without punctuation and legal-form words", () =>
        {
            string N(string s) => RulePackLoader.NormalizeCompany(s);
            Eq(N("Adobe Inc."), N("adobe")); Eq(N("GOG sp. z o.o."), N("GOG")); Eq(N("Epic Games, Inc."), N("Epic Games"));
            Eq(N("Valve Corporation"), N("VALVE")); True(N("Microsoft") != N("Microsoft Edge"));
        });

        // ---------------- conditions ----------------
        Add("conditions: operators, path normalisation, absent fields", () =>
        {
            var f = F("Foo App.lnk", @"C:\Program Files\Foo\Foo.exe", "--a --b");
            bool M(string field, string op, string v) => ConditionMatcher.Matches(new Condition { Field = field, Op = op, Value = v }, f);
            True(M("exeName", "equals", "FOO.EXE")); True(M("targetPath", "contains", "/program files/foo/")); True(M("targetPath", "startsWith", @"c:\PROGRAM FILES"));
            True(M("args", "endsWith", "--B")); True(M("args", "notContains", "--c")); True(!M("args", "notContains", "--a")); True(M("fileName", "equals", "foo app"));
            True(M("exeName", "regex", @"^foo\.exe$")); True(M("kind", "equals", "lnk"));
            True(!M("company", "equals", "x"), "absent field: equals is false");
            True(M("company", "notEquals", "x") && M("company", "notContains", "x"), "absent field: negations are true");
        });

        Add("conditions: Turkish dotted/dotless I does not break name matching", () =>
        {
            var f = F("Riot İstemcisi.lnk", @"C:\Riot Games\Riot Client\RiotClientServices.exe");
            True(ConditionMatcher.Matches(new Condition { Field = "fileName", Op = "contains", Value = "riot istemcisi" }, f));
            True(ConditionMatcher.Matches(new Condition { Field = "fileName", Op = "equals", Value = "RIOT ISTEMCISI" }, f));
        });

        Add("conditions: a catastrophic regex cannot hang the scan", () =>
        {
            var f = F(new string('a', 60) + "!.lnk", @"C:\x\" + new string('a', 60) + "!.exe");
            var sw = Stopwatch.StartNew();
            var r = ConditionMatcher.Matches(new Condition { Field = "exeName", Op = "regex", Value = "^(a+)+$" }, f);
            True(sw.ElapsedMilliseconds < 3000, $"took {sw.ElapsedMilliseconds} ms"); True(!r);
        });

        // ---------------- engine: platforms ----------------
        Add("engine: Steam shortcut with a matching appmanifest → Steam game, high confidence, no store-as-publisher", () =>
        {
            var game = new GameMatch(new InstalledGame("Steam", "730", "Counter-Strike 2", null), "steam URL app id 730 matches an installed appmanifest", 0.99);
            var c = C(F("CS2.url", url: "steam://rungameid/730", game: game));
            Eq(EntryKind.Game, c.Kind); Eq("Steam", c.PlatformName); Eq("Counter-Strike 2", c.AppName); Eq(null, c.PublisherName);
            Eq(ConfidenceLevel.High, c.Level); True(c.Score > 0.99); Eq("Oyunlar", c.CategoryName);
        });

        Add("engine: Steam URL alone (game not installed any more) is still recognised as Steam", () =>
        {
            var c = C(F("Old Game.url", url: "steam://rungameid/12345"));
            Eq("Steam", c.PlatformName); Eq(EntryKind.Game, c.Kind); Eq("Old Game", c.AppName); Eq(ConfidenceLevel.High, c.Level);
        });

        Add("engine: Epic shortcuts are recognised without any launcher record (URL scheme + install folder)", () =>
        {
            var c = C(F("Ready or Not.url", url: "com.epicgames.launcher://apps/aaa%3Abbb%3Accc?action=launch&silent=true", icon: @"C:\Program Files\Epic Games\ReadyOrNot\ReadyOrNot.exe"));
            Eq("Epic Games", c.PlatformName); Eq(EntryKind.Game, c.Kind); Eq(ConfidenceLevel.High, c.Level);
        });

        Add("engine: GOG game started through GalaxyClient is a GOG game; GalaxyClient itself is the launcher", () =>
        {
            var gameC = C(F("DOOM (2016).lnk", @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe", "/gameId=1390579243 /command=runGame /path=\"C:\\GOG Games\\DOOM\"", icon: @"C:\GOG Games\DOOM\goggame-1390579243.ico",
                exe: new ExeFacts("GOG.com", "GOG GALAXY", null, "GOG sp. z o.o.", true)));
            Eq(EntryKind.Game, gameC.Kind); Eq("GOG Galaxy", gameC.PlatformName); Eq(null, gameC.PublisherName); Eq(ConfidenceLevel.High, gameC.Level);
            var launcher = C(F("GOG GALAXY.lnk", @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe", exe: new ExeFacts("GOG.com", "GOG GALAXY", null, null, null)));
            Eq(EntryKind.Launcher, launcher.Kind); Eq("GOG Galaxy", launcher.AppName);
        });

        Add("engine: Riot client vs Riot game (launch arguments) and Turkish file name", () =>
        {
            var client = C(F("Riot İstemcisi.lnk", @"C:\Riot Games\Riot Client\RiotClientServices.exe"));
            Eq(EntryKind.Launcher, client.Kind); Eq("Riot Games", client.PlatformName); Eq(ConfidenceLevel.High, client.Level);
            var game = C(F("VALORANT.lnk", @"C:\Riot Games\Riot Client\RiotClientServices.exe", "--launch-product=valorant --launch-patchline=live"));
            Eq(EntryKind.Game, game.Kind); Eq("Riot Games", game.PlatformName);
        });

        Add("engine: Battle.net, Xbox and EA App games are recognised from arguments / URL schemes", () =>
        {
            Eq("Battle.net", C(F("Overwatch.lnk", @"C:\Program Files (x86)\Battle.net\Battle.net Launcher.exe", "--exec=\"launch Pro\"")).PlatformName);
            Eq("Xbox", C(F("Forza.url", url: "ms-xbl-3d6e9c96://default")).PlatformName);
            Eq("Xbox", C(F("Halo.lnk", @"C:\XboxGames\Halo\Content\halo.exe")).PlatformName);
            Eq("EA App", C(F("FIFA.url", url: "origin2://game/launch/?offerIds=1234")).PlatformName);
            Eq("Ubisoft Connect", C(F("Far Cry.url", url: "uplay://launch/5/0")).PlatformName);
        });

        Add("engine: Steam client is a launcher, a game started via steam.exe -applaunch is a game", () =>
        {
            var client = C(F("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe"));
            Eq(EntryKind.Launcher, client.Kind); Eq("Valve", client.PublisherName);
            var game = C(F("Half-Life.lnk", @"C:\Program Files (x86)\Steam\steam.exe", "-applaunch 70"));
            Eq(EntryKind.Game, game.Kind); Eq("Steam", game.PlatformName);
        });

        // ---------------- engine: programs ----------------
        Add("engine: browser web apps are web apps, not Chrome/Edge and not 'made by Google'", () =>
        {
            var pwa = C(F("Claude.lnk", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "--profile-directory=Default --app-id=abcdef", exe: new ExeFacts("Google LLC", "Google Chrome", null, "Google LLC", true)));
            Eq(EntryKind.WebApp, pwa.Kind); Eq(null, pwa.PublisherName); Eq("Web uygulamaları", pwa.CategoryName); True(pwa.AppId != "google-chrome");
            Eq("Google Chrome", C(F("Google Chrome.lnk", @"C:\Program Files\Google\Chrome\Application\chrome.exe", exe: new ExeFacts("Google LLC", "Google Chrome", null, "Google LLC", true))).AppName);
            Eq(EntryKind.WebApp, C(F("Teams.lnk", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge_proxy.exe", "--app-id=xyz")).Kind);
        });

        Add("engine: Adobe Photoshop by exe + product; category follows the language", () =>
        {
            var f = F("Photoshop 2025.lnk", @"C:\Program Files\Adobe\Adobe Photoshop 2025\Photoshop.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Photoshop", null, "Adobe Inc.", true));
            var tr = C(f, "tr"); var en = C(f, "en");
            Eq("Adobe Photoshop", tr.AppName); Eq("Adobe", tr.PublisherName); Eq("Tasarım", tr.CategoryName); Eq("Design", en.CategoryName);
            Eq(ConfidenceLevel.High, tr.Level); Eq(EntryKind.Program, tr.Kind);
        });

        Add("engine: look-alike products do not get mixed up (Lightroom/Classic, Acrobat/Reader, Visual Studio/Code)", () =>
        {
            Eq("Adobe Lightroom Classic", C(F("Adobe Lightroom Classic.lnk", @"C:\Program Files\Adobe\Adobe Lightroom Classic\Lightroom.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Lightroom Classic", null, null, null))).AppName);
            Eq("Adobe Lightroom", C(F("Adobe Lightroom.lnk", @"C:\Program Files\Adobe\Adobe Lightroom\lightroom.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Lightroom", null, null, null))).AppName);
            Eq("Adobe Acrobat Reader", C(F("Acrobat Reader.lnk", @"C:\Program Files\Adobe\Reader\AcroRd32.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Acrobat Reader", null, null, null))).AppName);
            Eq("Adobe Acrobat", C(F("Adobe Acrobat.lnk", @"C:\Program Files\Adobe\Acrobat\Acrobat.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Acrobat", null, null, null))).AppName);
            Eq("Visual Studio Code", C(F("Visual Studio Code.lnk", @"C:\Users\x\AppData\Local\Programs\Microsoft VS Code\Code.exe", exe: new ExeFacts("Microsoft Corporation", "Visual Studio Code", null, null, null))).AppName);
            Eq("Visual Studio", C(F("Visual Studio 2022.lnk", @"C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\devenv.exe", exe: new ExeFacts("Microsoft Corporation", "Microsoft Visual Studio 2022", null, null, null))).AppName);
        });

        Add("engine: Discord's Update.exe --processStart launcher is still Discord", () =>
        {
            var c = C(F("Discord.lnk", @"C:\Users\x\AppData\Local\Discord\Update.exe", "--processStart Discord.exe", exe: new ExeFacts("Discord Inc.", "Discord", null, null, null)));
            Eq("Discord", c.AppName); Eq(ConfidenceLevel.High, c.Level); Eq("İletişim", c.CategoryName);
        });

        Add("engine: misleading file metadata does not win over the program identity (Python-bundled Nmap, junk publisher text)", () =>
        {
            var nmap = C(F("Nmap - Zenmap GUI.lnk", @"C:\Program Files (x86)\Nmap\zenmap\bin\pythonw.exe", "-c \"import zenmap\"", exe: new ExeFacts("Python Software Foundation", "Python", null, "Nmap Software LLC", true)));
            Eq("Nmap / Zenmap", nmap.AppName); Eq("Nmap Project", nmap.PublisherName);
            var pinokio = C(F("Pinokio.lnk", @"C:\Users\x\AppData\Local\Programs\Pinokio\Pinokio.exe", exe: new ExeFacts("https://twitter.com/cocktailpeanut", "Pinokio", null, null, null)));
            Eq("Pinokio", pinokio.AppName); Eq(null, pinokio.PublisherName); Eq(ConfidenceLevel.High, pinokio.Level);
        });

        Add("engine: a confirmed publisher lifts a weakly-matched app to a usable level", () =>
        {
            var c = C(F("Logitech G HUB.lnk", @"C:\Program Files\LGHUB\something_else.exe", exe: new ExeFacts("Logitech, Inc.", null, null, "Logitech Inc", true)));
            Eq("Logitech G HUB", c.AppName); Eq("Logitech", c.PublisherName); True(c.Level != ConfidenceLevel.Low);
            True(c.Evidence.Any(e => e.Code == "publisher-agrees"), "explains the boost");
        });

        Add("engine: publisher-only evidence — confirmed by several sources → medium; a lone, unsigned file-info string stays unknown but is shown as a hint", () =>
        {
            var confirmed = C(F("Some Tool.lnk", @"C:\Program Files\Some	ool.exe", exe: new ExeFacts("Gen Digital Inc.", "Some Tool", null, "Gen Digital Inc.", true)));
            Eq("Gen Digital", confirmed.PublisherName); Eq(null, confirmed.AppName); Eq(ConfidenceLevel.Medium, confirmed.Level);
            var lone = C(F("Some Tool.lnk", @"C:\Program Files\Some	ool.exe", exe: new ExeFacts("Gen Digital Inc.", "Some Tool", null, null, null)));
            Eq("Gen Digital", lone.PublisherName); Eq(ConfidenceLevel.Low, lone.Level); True(lone.IsUnknown);
            var none = C(F("SplitWire-Turkey.lnk", @"C:\Program Files\SplitWire\SplitWire.exe"));
            Eq(EntryKind.Unknown, none.Kind); Eq(ConfidenceLevel.Low, none.Level); True(none.IsUnknown); Eq(0.0, none.Score);
        });

        Add("engine: an invalid signature is weak evidence, a valid one is strong", () =>
        {
            ShortcutFacts G(bool? valid) => F("Tool.lnk", @"C:\x\tool.exe", exe: new ExeFacts(null, null, null, "Adobe Inc.", valid));
            var good = C(G(true)); var unknown = C(G(null)); var bad = C(G(false));
            True(good.Score > unknown.Score && unknown.Score > bad.Score, $"{good.Score} > {unknown.Score} > {bad.Score}");
            Eq(ConfidenceLevel.Low, bad.Level); True(good.Level != ConfidenceLevel.Low);
        });

        Add("engine: two equally plausible apps reduce confidence instead of guessing", () =>
        {
            var pack = RulePackLoader.LoadValidated("""
                {"schemaVersion":1,"packId":"t","version":"1","publishers":[],"categories":[],"platforms":[],"apps":[
                 {"id":"a","name":"App A","rules":[{"weight":0.9,"all":[{"field":"exeName","op":"equals","value":"x.exe"}]}]},
                 {"id":"b","name":"App B","rules":[{"weight":0.88,"all":[{"field":"exeName","op":"equals","value":"x.exe"}]}]}]}
                """);
            var c = new RecognitionEngine(pack).Classify(F("X.lnk", @"C:\x.exe"));
            True(c.Score < 0.8, c.Score.ToString()); True(c.Evidence.Any(e => e.Code == "conflict"));
        });

        // ---------------- user rules ----------------
        Add("engine: a taught rule beats the built-in pack and carries its folder", () =>
        {
            var f = F("Photoshop.lnk", @"C:\Program Files\Adobe\Photoshop.exe");
            var rule = new ResolvedUserRule(7, "mine", [new Condition { Field = "fingerprint", Op = "equals", Value = f.Fingerprint }], "My Editor", null, null, "Benim", EntryKind.Program, 42);
            var c = Engine("tr", [rule]).Classify(f);
            Eq("My Editor", c.AppName); Eq(1.0, c.Score); Eq(7L, c.UserRuleId); Eq(42L, c.UserFolderId); Eq("Benim", c.CategoryName);
            Eq("Adobe Photoshop", Engine().Classify(f).AppName);   // without the rule the pack answer is unchanged
        });

        // ---------------- installed-program index ----------------
        Add("installed index: exact icon beats folder; longest folder wins; generic folders never match", () =>
        {
            var apps = new[]
            {
                new InstalledApp("Suite", "Vendor", null, @"C:\Program Files\Vendor", null),
                new InstalledApp("Suite Tool", "Vendor", null, @"C:\Program Files\Vendor\Tool", @"C:\Program Files\Vendor\Tool\tool.exe,0"),
                new InstalledApp("Generic", "Evil", null, @"C:\Program Files", null),
                new InstalledApp("Windowsy", "Evil", null, @"C:\Windows", null),
            };
            var idx = new InstalledAppIndex(apps, [@"C:\Program Files", @"C:\Windows"]);
            Eq("Suite Tool", idx.Find(@"C:\Program Files\Vendor\Tool\tool.exe")!.App.Name);
            Eq("icon", idx.Find(@"C:\Program Files\Vendor\Tool\tool.exe")!.By);
            Eq("Suite Tool", idx.Find(@"C:\Program Files\Vendor\Tool\other.exe")!.App.Name);
            Eq("Suite", idx.Find(@"c:/program files/vendor/x.exe")!.App.Name);
            True(idx.Find(@"C:\Program Files\Unrelated\a.exe") == null && idx.Find(@"C:\Windows\notepad.exe") == null, "generic roots must not match");
            True(idx.Find(@"C:\Program Files\VendorOther\a.exe") == null, "folder boundary respected");
        });

        // ---------------- facts + service ----------------
        Add("service: Epic .egstore marker is found by walking up from the executable", () =>
        {
            var root = Tmp.Dir(); var game = Path.Combine(root, "Epic Games", "CoolGame");
            Directory.CreateDirectory(Path.Combine(game, ".egstore")); Directory.CreateDirectory(Path.Combine(game, "Binaries", "Win64"));
            File.WriteAllText(Path.Combine(game, ".egstore", "ABC123.mancpn"), """{"FormatVersion":0,"AppName":"CoolGameArtifact","CatalogItemId":"x","CatalogNamespace":"y"}""");
            var exe = Path.Combine(game, "Binaries", "Win64", "cool.exe");
            var ctx = new ClassificationContext();
            var facts = FactsBuilder.Build(Scanned("Cool Game.lnk", exe), ctx);
            Eq("Epic Games", facts.Launcher?.Game.Platform); Eq("CoolGameArtifact", facts.Launcher?.Game.Id);
            var c = Engine().Classify(facts);
            Eq("Epic Games", c.PlatformName); Eq(EntryKind.Game, c.Kind);
        });

        Add("service: end to end with fake providers (exe info, installed apps, launcher games)", () =>
        {
            var inst = new InstalledAppIndex([new InstalledApp("Cheat Engine 7.5", "Cheat Engine", "7.5", @"C:\Program Files\Cheat Engine 7.5", null)], [@"C:\Program Files"]);
            var games = new[] { new InstalledGame("Steam", "730", "Counter-Strike 2", @"D:\Steam\steamapps\common\CS2") };
            var svc = new ClassificationService(Engine(), new ClassificationContext { Games = games, Apps = inst, Exe = new FakeExe(), EgStore = _ => null });
            var r = svc.ClassifyAll([
                Scanned("CS2.url", url: "steam://rungameid/730"),
                Scanned("Cheat Engine.lnk", @"C:\Program Files\Cheat Engine 7.5\cheatengine-x86_64.exe"),
                Scanned("Photoshop.lnk", @"C:\Program Files\Adobe\Photoshop.exe"),
                Scanned("Mystery.lnk", @"C:\Program Files\Mystery\m.exe"),
            ]);
            Eq("Steam", r[0].Result.PlatformName); Eq("Cheat Engine", r[1].Result.AppName); Eq("Adobe Photoshop", r[2].Result.AppName);
            True(r[3].Result.IsUnknown, "unknown stays unknown");
            Eq("Cheat Engine 7.5", r[1].Facts.Installed?.App.Name);
        });

        // ---------------- game matcher / launcher parsers ----------------
        Add("game matcher: GOG /gameId, icon inside install folder, URL ids; strongest evidence first", () =>
        {
            var gog = new InstalledGame("GOG Galaxy", "1390579243", "DOOM", @"C:\GOG Games\DOOM");
            var games = new[] { gog, new InstalledGame("Steam", "730", "CS2", @"D:\Steam\steamapps\common\CS2") };
            Eq(0.97, GameMatcher.Match(@"C:\GOG Galaxy\GalaxyClient.exe", null, games, "/gameId=1390579243 /command=runGame")!.Confidence);
            Eq("DOOM", GameMatcher.Match(@"C:\GOG Galaxy\GalaxyClient.exe", null, games, null, @"C:\GOG Games\DOOM\goggame-1.ico")!.Game.Name);
            Eq(0.85, GameMatcher.Match(null, null, games, null, @"c:/gog games/doom/x.ico")!.Confidence);
            True(GameMatcher.Match(@"C:\GOG Galaxy\GalaxyClient.exe", null, games, "/gameId=999") == null);
            Eq(0.99, GameMatcher.Match(@"C:\x.exe", "steam://rungameid/730", games)!.Confidence);
        });

        Add("epic parsers: LauncherInstalled.dat and tolerant .egstore reading", () =>
        {
            var g = EpicLocator.ParseLauncherInstalled("""{"InstallationList":[{"InstallLocation":"C:\\Program Files\\Epic Games\\ReadyOrNot","ArtifactId":"abc","AppName":"abc"},{"InstallLocation":"","ArtifactId":"zzz"}]}""");
            Eq(1, g.Count); Eq("ReadyOrNot", g[0].Name); Eq("abc", g[0].Id);
            Eq(0, EpicLocator.ParseLauncherInstalled("""{"other":1}""").Count);
            var dir = Tmp.Dir(); Directory.CreateDirectory(Path.Combine(dir, ".egstore"));
            True(EpicLocator.TryReadEgStore(dir) == null, "empty egstore");
            File.WriteAllText(Path.Combine(dir, ".egstore", "bad.mancpn"), "not json");
            True(EpicLocator.TryReadEgStore(dir) == null, "corrupt file must not throw");
            File.WriteAllText(Path.Combine(dir, ".egstore", "ok.mancpn"), """{"appname":"lower-case-key"}""");
            Eq("lower-case-key", EpicLocator.TryReadEgStore(dir)!.Id);
        });

        // ---------------- same-app groups / demos ----------------
        Add("same-app: broken Epic shortcut is grouped with the working one; unrelated names are not", () =>
        {
            var svc = new ClassificationService(Engine(), new ClassificationContext { EgStore = _ => null });
            var items = svc.ClassifyAll([
                Scanned("Ready or Not.url", url: "com.epicgames.launcher://apps/a%3Ab%3Ac", icon: @"C:\Program Files\Epic Games\ReadyOrNot\ReadyOrNot.exe"),
                Scanned("ReadyOrNotEGS.lnk", @"C:\Users\x\Epic Games\ReadyOrNot\ReadyOrNotEGS.exe", missing: true),
                Scanned("Word.lnk", @"C:\o\WINWORD.EXE"), Scanned("Excel.lnk", @"C:\o\EXCEL.EXE"),
            ]);
            var g = SameAppFinder.Find(items);
            Eq(1, g.Count); Eq("probable", g[0].Strength); True(g[0].Items.Any(i => i.Shortcut.FileName == "ReadyOrNotEGS.lnk"));
        });

        Add("same-app: two shortcuts of one Steam game are a strong group; identical shortcuts are left to the duplicate finder", () =>
        {
            var game = new InstalledGame("Steam", "730", "CS2", @"D:\steamapps\common\CS2");
            var svc = new ClassificationService(Engine(), new ClassificationContext { Games = [game], EgStore = _ => null });
            var strong = SameAppFinder.Find(svc.ClassifyAll([Scanned("CS2.url", url: "steam://rungameid/730"), Scanned("Counter Strike.lnk", @"D:\steamapps\common\CS2\cs2.exe")]));
            Eq(1, strong.Count); Eq("same-program", strong[0].Strength);
            var same = SameAppFinder.Find(svc.ClassifyAll([Scanned("A.url", url: "steam://rungameid/730"), Scanned("B.url", url: "steam://rungameid/730")]));
            Eq(0, same.Count);
        });

        Add("same-app: similar names alone are not enough (different, unrelated programs stay apart)", () =>
        {
            var svc = new ClassificationService(Engine(), new ClassificationContext { EgStore = _ => null });
            var items = svc.ClassifyAll([Scanned("Foo Studio.lnk", @"C:oo.exe"), Scanned("Foo Studio Helper.lnk", @"C:\helper.exe")]);
            Eq(0, SameAppFinder.Find(items).Count);
        });

        Add("demo detector: demos/prologues yes, look-alike words no", () =>
        {
            foreach (var y in new[] { "Bakery Simulator Demo", "Tobacco Shop Simulator Prologue", "Schedule I Free Sample", "Game PLAYTEST", "Cool Game (Trial)" }) True(DemoDetector.IsDemo(y), y);
            foreach (var n in new[] { "Demon's Souls", "Demolition Derby", "Control Ultimate Edition", "Remodel", "" }) True(!DemoDetector.IsDemo(n), n);
        });

        // ---------------- privacy ----------------
        Add("redactor: Turkish user names are masked in plain and JSON-escaped form, and leaks abort the write", () =>
        {
            var r = new Redactor(true, @"C:\Users\Çağrı", "Çağrı");
            Eq(@"%USERPROFILE%\Desktop", r.Apply(@"C:\Users\Çağrı\Desktop"));
            Eq("%USERPROFILE%\\\\Desktop", r.Apply("C:\\\\Users\\\\Çağrı\\\\Desktop"));
            var json = r.SerializeAndRedact(new { P = @"C:\Users\Çağrı\AppData", Name = "x" });
            True(!json.Contains("Çağrı") && !json.Contains("\\u00C7") && json.Contains("%USERPROFILE%"), json);
            // A user literally named "user": our own "<user>" placeholder must not be mistaken for a leak.
            var plain = new Redactor(true, @"C:\Users\user", "user").SerializeAndRedact(new { P = @"C:\Users\user\Desktop", Q = "by user" });
            True(plain.Contains("%USERPROFILE%") && plain.Contains("<user>") && !plain.Contains(@"Users\\user"), plain);
            Eq("Çağrı", new Redactor(false, @"C:\Users\Çağrı", "Çağrı").Apply("Çağrı"));
        });

        Add("path util: file names of Windows paths work on any OS", () =>
        {
            Eq("a.exe", PathUtil.FileName(@"C:\x\y\a.exe")); Eq("a.exe", PathUtil.FileName("\"C:/x/a.exe\"")); Eq("a.exe", PathUtil.FileName("a.exe")); Eq("", PathUtil.FileName(null));
        });
    }

    private sealed class FakeExe : IExeInfoProvider
    {
        public ExeFacts? Read(string exePath) => exePath.EndsWith("Photoshop.exe", StringComparison.OrdinalIgnoreCase)
            ? new ExeFacts("Adobe Inc.", "Adobe Photoshop", null, "Adobe Inc.", true) : null;
    }
}
