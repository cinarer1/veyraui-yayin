using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;
using static VeyraUI.Tests.RecognitionTests;

namespace VeyraUI.Tests;

public static class PlacementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static (SqliteStore Store, FolderService Folders) Setup(bool template = true, bool bind = true)
    {
        var s = SqliteStore.OpenInMemory();
        var f = new FolderService(s);
        if (template) f.ApplyTemplate(VeyraUI.Core.Folders.FolderTemplates.Default(true));
        if (bind) PlacementPlanner.AutoBind(s, Builtin, Now);
        return (s, f);
    }

    private static Classification Cl(ShortcutFacts f, string lang = "tr") => Engine(lang).Classify(f);
    private static string Path_(PlacementSuggestion p) => p.FolderPath == null ? "?" : string.Join("/", p.FolderPath);

    public static void Register()
    {
        Add("bindings: template folders are bound to matching platforms, publishers, categories and 'other games'", () =>
        {
            var (s, _) = Setup(bind: false); using var _s = s;
            var n = PlacementPlanner.AutoBind(s, Builtin, Now);
            True(n >= 14, n.ToString());
            True(s.FolderBindings.FindByEntity(BindingKinds.Platform, VeyraUI.Core.Text.Names.Key("Steam")) != null);
            True(s.FolderBindings.FindByEntity(BindingKinds.Publisher, VeyraUI.Core.Text.Names.Key("Adobe")) != null);
            True(s.FolderBindings.FindByEntity(BindingKinds.Category, VeyraUI.Core.Text.Names.Key("Tasarım")) != null);
            True(s.FolderBindings.FindByEntity(BindingKinds.Special, BindingKinds.SpecialOtherGames) != null);
            Eq(0, PlacementPlanner.AutoBind(s, Builtin, Now));   // idempotent
        });

        Add("placement: a Steam game goes to the Steam folder", () =>
        {
            var (s, _) = Setup(); using var _s = s;
            var game = new GameMatch(new InstalledGame("Steam", "1", "Redmatch 2", null), "x", 0.99);
            var c = Cl(F("Redmatch 2.url", url: "steam://rungameid/1", game: game));
            var p = new PlacementPlanner(s, true, true).Suggest(c, "Redmatch 2.url");
            Eq("Oyunlar/Steam", Path_(p)); True(!p.NeedsUserChoice);
        });

        Add("placement: demos are proposed into a 'Demolar' subfolder (created only after confirmation); setting can switch it off", () =>
        {
            var (s, f) = Setup(); using var _s = s;
            var c = Cl(F("Bakery Simulator Demo.url", url: "steam://rungameid/5"));
            var p = new PlacementPlanner(s, true, true).Suggest(c, "Bakery Simulator Demo.url");
            Eq("Oyunlar/Steam", Path_(p)); Eq("Demolar", p.NewSubfolderName); True(p.NewSubfolderParentId != null);
            var off = new PlacementPlanner(s, true, false).Suggest(c, "Bakery Simulator Demo.url");
            Eq(null, off.NewSubfolderName);
            Eq("Demos", new PlacementPlanner(s, false, true).Suggest(c, "x Demo").NewSubfolderName);   // English name when the app is English
            var steam = f.FindByPath(["Oyunlar", "Steam"])!; f.Create(steam.Id, "Demolar");
            var existing = new PlacementPlanner(s, true, true).Suggest(c, "Bakery Simulator Demo.url");
            Eq("Oyunlar/Steam/Demolar", Path_(existing)); Eq(null, existing.NewSubfolderName);
        });

        Add("placement: programs follow app → publisher → category bindings", () =>
        {
            var (s, _) = Setup(); using var _s = s;
            var planner = new PlacementPlanner(s, true, true);
            Eq("Programlar/Adobe", Path_(planner.Suggest(Cl(F("Photoshop.lnk", @"C:\Program Files\Adobe\Photoshop.exe", exe: new ExeFacts("Adobe Inc.", "Adobe Photoshop", null, null, null))), "Photoshop")));
            Eq("Programlar/Microsoft", Path_(planner.Suggest(Cl(F("Word.lnk", @"C:\o\WINWORD.EXE")), "Word")));
            Eq("Programlar/Geliştirme", Path_(planner.Suggest(Cl(F("Postman.lnk", @"C:\p\Postman.exe")), "Postman")));
            Eq("Programlar/Yardımcı araçlar", Path_(planner.Suggest(Cl(F("7-Zip File Manager.lnk", @"C:\7z\7zFM.exe")), "7-Zip")));
        });

        Add("placement: launchers, unknowns and unbound categories ask the user instead of guessing; the new template folders are used", () =>
        {
            var (s, f) = Setup(); using var _s = s;
            var planner = new PlacementPlanner(s, true, true);
            var launcher = planner.Suggest(Cl(F("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe")), "Steam");
            True(launcher.NeedsUserChoice && launcher.FolderId == null, "launcher: ask");
            True(planner.Suggest(Cl(F("Mystery.lnk", @"C:\m.exe")), "Mystery").NeedsUserChoice, "unknown: ask");

            Eq("Programlar/Web uygulamaları", Path_(planner.Suggest(Cl(F("Claude.lnk", @"C:\Chrome\chrome_proxy.exe", "--app-id=a")), "Claude")));
            Eq("Programlar/İletişim", Path_(planner.Suggest(Cl(F("Discord.lnk", @"C:\d\Update.exe", "--processStart Discord.exe")), "Discord")));
            Eq("Programlar/Medya", Path_(planner.Suggest(Cl(F("Spotify.lnk", @"C:\s\Spotify.exe")), "Spotify")));

            var media = s.FolderBindings.FindByEntity(BindingKinds.Category, VeyraUI.Core.Text.Names.Key("Medya"))!;
            s.FolderBindings.Delete(media.Id);                                                    // a category the user has no folder for
            True(new PlacementPlanner(s, true, true).Suggest(Cl(F("Spotify.lnk", @"C:\s\Spotify.exe")), "Spotify").NeedsUserChoice, "unbound category: ask");
        });

        Add("placement: a bound 'launchers' folder is used, and the user can re-bind a category to a folder of their own choice", () =>
        {
            var (s, f) = Setup(); using var _s = s;
            var l = f.Create(null, "Başlatıcılar"); var w = f.Create(null, "Benim web uygulamalarım");
            BindingService.Set(s, "launchers", null, ["Başlatıcılar"], Now);
            BindingService.Set(s, "category", "Web uygulamaları", ["Benim web uygulamalarım"], Now);   // replaces the template's automatic binding
            var planner = new PlacementPlanner(s, true, true);
            Eq("Başlatıcılar", Path_(planner.Suggest(Cl(F("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe")), "Steam")));
            Eq("Benim web uygulamalarım", Path_(planner.Suggest(Cl(F("Claude.lnk", @"C:\Chrome\chrome_proxy.exe", "--app-id=a")), "Claude")));
        });

        Add("placement: games of a platform without its own folder go to 'Diğer oyunlar'", () =>
        {
            var (s, f) = Setup(); using var _s = s;
            var steam = f.FindByPath(["Oyunlar", "Steam"])!;
            foreach (var b in s.FolderBindings.ByFolder(steam.Id)) s.FolderBindings.Delete(b.Id);
            var p = new PlacementPlanner(s, true, true).Suggest(Cl(F("G.url", url: "steam://rungameid/9")), "G");
            Eq("Oyunlar/Diğer oyunlar", Path_(p));
        });

        Add("placement: a folder chosen inside a taught rule wins; deleting that folder cleans up bindings and rules", () =>
        {
            var (s, f) = Setup(); using var _s = s;
            var mine = f.Create(null, "Benim klasörüm");
            var facts = F("Tool.lnk", @"C:\t\tool.exe");
            Teaching.Teach(s, facts, new TeachInput("Tool", null, null, null, null, mine.Id), Now);
            s.FolderBindings.Add(new FolderBinding(0, BindingKinds.Category, "zzz", mine.Id, Now));
            var c = Engine("tr", Teaching.LoadRules(s)).Classify(facts);
            Eq("Benim klasörüm", Path_(new PlacementPlanner(s, true, true).Suggest(c, "Tool")));
            f.Delete(mine.Id);
            True(s.FolderBindings.ByFolder(mine.Id).Count == 0, "bindings removed");
            Eq(null, s.UserRules.List().Single().FolderId);
        });

        // ---------------- teaching ----------------
        Add("teaching: creates the entities and a rule; the same shortcut is then recognised", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var facts = F("Cheat Engine.lnk", @"C:\CE\ce.exe");
            True(Engine().Classify(facts).IsUnknown, "unknown before teaching");
            var rule = Teaching.Teach(s, facts, new TeachInput("Cheat Engine", "Dark Byte", null, "Yardımcı araçlar", null, null), Now);
            True(s.Publishers.FindByName("dark byte") != null && s.Categories.FindByName("Yardımcı araçlar") != null && s.Apps.FindByName("cheat engine").Count == 1);
            var c = Engine("tr", Teaching.LoadRules(s)).Classify(facts);
            Eq("Cheat Engine", c.AppName); Eq("Dark Byte", c.PublisherName); Eq(ConfidenceLevel.High, c.Level); Eq(rule.Id, c.UserRuleId);
            Teaching.Teach(s, F("Other.lnk", @"C:\o\o.exe"), new TeachInput("Cheat Engine", "dark byte", null, null, null, null), Now);
            Eq(1, s.Apps.FindByName("Cheat Engine").Count);       // names are reused, never duplicated
            Eq(1, s.Publishers.List().Count);
        });

        Add("teaching: scope controls how far a rule reaches", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var a = F("A.lnk", @"C:\Tools\X\x.exe", "--one"); var b = F("B.lnk", @"C:\Tools\X\x.exe", "--two"); var other = F("C.lnk", @"C:\Tools\X\sub\y.exe");
            Teaching.Teach(s, a, new TeachInput("X One", null, null, null, null, null, TeachScope.ThisShortcut), Now);
            var eng = () => Engine("tr", Teaching.LoadRules(s));
            Eq("X One", eng().Classify(a).AppName); True(eng().Classify(b).IsUnknown, "different arguments are a different shortcut");
            Teaching.Teach(s, a, new TeachInput("X Any", null, null, null, null, null, TeachScope.SameExecutable), Now);
            Eq("X Any", eng().Classify(b).AppName); True(eng().Classify(other).IsUnknown);
            Teaching.Teach(s, a, new TeachInput("X Folder", null, null, null, null, null, TeachScope.SameFolder), Now);
            Eq("X Folder", eng().Classify(other).AppName);
        });

        Add("teaching: invalid requests fail cleanly and nothing is half-saved", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var f = F("A.lnk", @"C:\a.exe");
            Throws<ArgumentException>(() => Teaching.Teach(s, f, new TeachInput(null, null, null, null, null, null), Now));
            ThrowsVeyraUI(VeyraUIError.FolderNotFound, () => Teaching.Teach(s, f, new TeachInput("A", "NewPub", null, null, null, 999), Now));
            Eq(0, s.Publishers.List().Count); Eq(0, s.UserRules.List().Count);
        });

        Add("teaching: a damaged stored rule is skipped, never breaks classification", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            s.UserRules.Add(new UserRule(0, "broken", "{ not json", null, null, null, null, null, null, Now));
            var f = F("A.lnk", @"C:\a.exe");
            Teaching.Teach(s, f, new TeachInput("A", null, null, null, null, null), Now);
            Eq(1, Teaching.LoadRules(s).Count);
        });

        Add("teaching: taught rules and bindings survive closing and reopening the database", () =>
        {
            var db = Path.Combine(Tmp.Dir(), "d.db"); var facts = F("A.lnk", @"C:\a.exe");
            using (var s = SqliteStore.Open(db)) { Teaching.Teach(s, facts, new TeachInput("App A", "Pub A", null, null, null, null), Now); new FolderService(s).ApplyTemplate(VeyraUI.Core.Folders.FolderTemplates.Default(true)); PlacementPlanner.AutoBind(s, Builtin, Now); }
            using var again = SqliteStore.Open(db);
            Eq("App A", Engine("tr", Teaching.LoadRules(again)).Classify(facts).AppName);
            True(again.FolderBindings.List().Count >= 14);
        });

        // ---------------- store v2 ----------------
        Add("store v2: bindings are unique per entity and protected by their folder; rules reference real entities", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var f = new FolderService(s).Create(null, "F");
            s.FolderBindings.Add(new FolderBinding(0, "Platform", "STEAM", f.Id, Now));
            ThrowsStore(StoreError.UniqueViolation, () => s.FolderBindings.Add(new FolderBinding(0, "Platform", "STEAM", f.Id, Now)));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.FolderBindings.Add(new FolderBinding(0, "Platform", "X", 9999, Now)));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.UserRules.Add(new UserRule(0, "r", "[]", 12345, null, null, null, null, null, Now)));
            Eq(f.Id, s.FolderBindings.FindByEntity("Platform", "STEAM")!.FolderId);
            True(s.FolderBindings.FindByEntity("Platform", "NOPE") == null);
            Eq(2, s.SchemaVersion);
        });

        Add("store v2: upgrading an existing v1 database keeps all data and adds the new tables", () =>
        {
            var dir = Tmp.Dir(); var db = Path.Combine(dir, "d.db");
            using (var v1 = SqliteStore.Open(db, new SqliteStoreOptions { Migrations = [SchemaMigrations.All[0]] }))
            {
                Eq(1, v1.SchemaVersion); v1.Publishers.Add(new Publisher(0, "Adobe", Sources.User, null, Now));
            }
            using var v2 = SqliteStore.Open(db, new SqliteStoreOptions { BackupDirectory = Path.Combine(dir, "bk") });
            Eq(2, v2.SchemaVersion); Eq("Adobe", v2.Publishers.List().Single().Name);
            Eq(0, v2.UserRules.List().Count);
            Eq(1, Directory.GetFiles(Path.Combine(dir, "bk")).Length);
        });
    }
}
