using VeyraUI.Core;
using VeyraUI.Core.Editing;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Sharing;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Demo;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage5Tests
{
    private static readonly byte[] Png = TestIcon.RenderPng(64, (200, 0, 0), (0, 0, 200));

    private static void With(Action<DemoEnvironment> body)
    {
        using var env = DemoEnvironment.Create("en");
        env.Backend.Refresh();
        body(env);
    }

    private static void Fails(VeyraUIError code, Action action)
    {
        try { action(); }
        catch (VeyraUIException e) { Eq(code, e.Code); return; }
        throw new Exception("expected " + code);
    }

    private static ShortcutRecord Shortcut(DemoEnvironment env, string file) => env.Backend.Store.Shortcuts.List().First(s => s.FileName == file);

    /// <summary>Adds a rule whose only condition is given.</summary>
    private static void Rule(DemoEnvironment env, string app, string field, string value, string op = "equals")
    {
        var store = env.Backend.Store;
        var id = store.Apps.Add(new AppEntry(0, app, null, null, null, Sources.User, null, DateTimeOffset.UtcNow)).Id;
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { new { field, op, value } });
        store.UserRules.Add(new UserRule(0, app, json, null, null, null, id, null, null, DateTimeOffset.UtcNow));
    }

    private static string FileWith(params string[] rules) => "{\"format\":\"veyraui-rules\",\"version\":1,\"rules\":[" + string.Join(",", rules) + "]}";
    private static string Entry(string field, string value, string app = "X", string op = "equals")
        => System.Text.Json.JsonSerializer.Serialize(new { app, field, op, value });

    public static void Register()
    {
        Add("editor: add, duplicate, invalid name, link a platform to a publisher", () => With(env =>
        {
            var ed = env.Backend.Entities;
            var pub = ed.Add(EntityType.Publisher, "  Acme  ");
            var plat = ed.Add(EntityType.Platform, "Acme Store");
            Eq("Acme", ed.List(EntityType.Publisher).Single().Name);
            Fails(VeyraUIError.DuplicateName, () => ed.Add(EntityType.Publisher, "ACME"));
            Fails(VeyraUIError.InvalidName, () => ed.Add(EntityType.App, "   "));
            Fails(VeyraUIError.InvalidName, () => ed.Add(EntityType.App, new string('a', 81)));
            ed.SetPublisher(EntityType.Platform, plat, pub);
            Eq("Acme", ed.List(EntityType.Platform).Single().PublisherName);
            Fails(VeyraUIError.EntityInUse, () => ed.Delete(EntityType.Publisher, pub));
            ed.SetPublisher(EntityType.Platform, plat, null);
            ed.Delete(EntityType.Publisher, pub);
            Eq(0, ed.List(EntityType.Publisher).Count);
            Fails(VeyraUIError.EntityNotFound, () => ed.Rename(EntityType.Publisher, pub, "Y"));
        }));

        Add("editor: a folder link follows a rename, but a built-in name keeps its link", () => With(env =>
        {
            var store = env.Backend.Store; var ed = env.Backend.Entities;
            var folder = env.Backend.Folders.Create(null, "F").Id;
            var own = ed.Add(EntityType.Platform, "My Store");
            var steam = ed.Add(EntityType.Platform, "Steam");
            store.FolderBindings.Add(new FolderBinding(0, BindingKinds.Platform, Core.Text.Names.Key("My Store"), folder, DateTimeOffset.UtcNow));
            store.FolderBindings.Add(new FolderBinding(0, BindingKinds.Platform, Core.Text.Names.Key("Steam"), folder, DateTimeOffset.UtcNow));
            ed.Rename(EntityType.Platform, own, "Other Store");
            ed.Rename(EntityType.Platform, steam, "My Steam");
            var keys = store.FolderBindings.List().Select(b => b.EntityKey).ToHashSet();
            True(keys.Contains(Core.Text.Names.Key("Other Store")) && !keys.Contains(Core.Text.Names.Key("My Store")), "moved");
            True(keys.Contains(Core.Text.Names.Key("Steam")), "built-in link kept");
        }));

        Add("editor: logo is validated, stored and read back", () => With(env =>
        {
            var ed = env.Backend.Entities;
            var id = ed.Add(EntityType.App, "Logo App");
            try { ed.SetLogo(EntityType.App, id, [1, 2, 3], "bad.png"); throw new Exception("accepted a broken image"); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException) { }
            True(ed.List(EntityType.App).Single(a => a.Id == id).LogoAssetId == null);
            ed.SetLogo(EntityType.App, id, Png, "ok.png");
            Eq(Png.Length, ed.ReadLogo(ed.List(EntityType.App).Single(a => a.Id == id))!.Length);
            ed.ClearLogo(EntityType.App, id);
            True(ed.List(EntityType.App).Single(a => a.Id == id).LogoAssetId == null);
        }));

        Add("sharing: export keeps portable rules and writes no user path or shortcut name", () => With(env =>
        {
            var store = env.Backend.Store;
            Rule(env, "By fingerprint", "fingerprint", Shortcut(env, "My Tool.lnk").Fingerprint);
            Rule(env, "Under profile", "targetPath", @"c:\users\jane\secret\tool.exe");
            Rule(env, "Profile folder", "targetPath", @"c:\users\jane\secret\", "startsWith");
            Rule(env, "Generic", "targetPath", @"c:\users\jane\app\update.exe");
            Rule(env, "Installed", "targetPath", @"c:\program files\vendor\thing.exe");
            var x = RuleSharing.Export(store);
            True(!x.Json.Contains("jane", StringComparison.OrdinalIgnoreCase) && !x.Json.Contains("secret") && !x.Json.Contains("My Tool.lnk"), x.Json);
            True(x.Rules.Any(r => r.App == "Installed" && r.Field == "targetPath"));
            True(x.Rules.Any(r => r.App == "Under profile" && r.Field == "exeName" && r.Value == "tool.exe"));
            True(x.Rules.All(r => r.App is not ("Profile folder" or "Generic")));
            Eq(2 + (x.Rules.Any(r => r.App == "By fingerprint") ? 0 : 1), x.Skipped);
        }));

        Add("sharing: unsafe or too broad entries are rejected", () => With(env =>
        {
            var p = RuleSharing.Preview(env.Backend.Store, FileWith(
                Entry("exeName", "update.exe"), Entry("exeName", @"a\b.exe"), Entry("url", "https://example.com/?token=1"),
                Entry("targetPath", @"c:\program files\", op: "startsWith"), Entry("targetPath", @"c:\program files\vendor", op: "startsWith"),
                Entry("targetPath", @"c:\windows\system32\x.exe"), Entry("targetPath", @"c:\program files\a\..\..\x.exe"),
                Entry("fileName", "x"), Entry("exeName", "ok.exe", app: new string('a', 81)), "null",
                Entry("exeName", "good.exe")));
            Eq(1, p.Rules.Count); Eq(10, p.Invalid);
        }));

        Add("sharing: a broken or foreign file is refused", () => With(env =>
        {
            var store = env.Backend.Store;
            foreach (var bad in new[] { "nonsense", "{}", "[]", FileWith().Replace("\"version\":1", "\"version\":2"),
                         FileWith(Enumerable.Repeat(Entry("exeName", "a.exe"), 501).ToArray()), new string(' ', 1_000_001) })
                Fails(VeyraUIError.InvalidRuleFile, () => RuleSharing.Preview(store, bad));
        }));

        Add("sharing: preview changes nothing, import adds rules once, own rules win", () => With(env =>
        {
            var store = env.Backend.Store;
            var mine = Shortcut(env, "My Tool.lnk");
            Rule(env, "Mine", "fingerprint", mine.Fingerprint);
            var exe = mine.Target![(mine.Target!.LastIndexOf('\\') + 1)..];
            var file = FileWith(Entry("exeName", exe, "Theirs"), Entry("exeName", "other.exe", "Other"), Entry("exeName", "OTHER.exe", "Again"));
            var p = RuleSharing.Preview(store, file);
            Eq(1, p.Rules.Count); Eq(1, p.Covered); Eq(1, p.Duplicates);
            Eq(1, store.UserRules.List().Count, "preview changes nothing");
            Eq(1, RuleSharing.Import(store, p, DateTimeOffset.UtcNow));
            Eq(2, store.UserRules.List().Count);
            True(store.UserRules.List().All(r => r.FolderId == null));
            Eq(0, RuleSharing.Preview(store, file).Rules.Count);
        }));
    }
}
