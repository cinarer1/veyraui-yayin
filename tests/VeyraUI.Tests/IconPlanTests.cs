using System.Text;
using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Model;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;
using static VeyraUI.Tests.RecognitionTests;

namespace VeyraUI.Tests;

public sealed class CountingNotifier : IShellNotifier
{
    public int Calls; public List<string> Folders = new();
    public void FolderChanged(string folderPath) { Calls++; Folders.Add(folderPath); }
}

public sealed class LogitechExe : IExeInfoProvider
{
    public ExeFacts? Read(string exePath) => exePath.Contains("lghub", StringComparison.OrdinalIgnoreCase) ? new ExeFacts("Logitech, Inc.", null, null, "Logitech Inc", true) : null;
}

public static class IconPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private static byte[] Ico(byte r, byte g, byte b) => FolderIconRenderer.BuildIco(new RgbaImage(8, 8, Fill(r, g, b)), FolderIconStyle.BadgeOnFolder);
    private static byte[] Fill(byte r, byte g, byte b) { var p = new byte[8 * 8 * 4]; for (var i = 0; i < p.Length; i += 4) { p[i] = r; p[i + 1] = g; p[i + 2] = b; p[i + 3] = 255; } return p; }
    private static byte[] LogoPng(byte r, byte g, byte b) => PngWriter.EncodeRgba(8, 8, Fill(r, g, b));

    // A complete fake desktop: template folders + bindings + scanned and classified shortcuts.
    private sealed class Setup : IDisposable
    {
        public Env E = new();
        public List<ClassifiedShortcut> Classified = new();
        public ClassificationService Svc;
        public Setup(bool template = true)
        {
            if (template) { E.Folders.ApplyTemplate(FolderTemplates.Default(true)); PlacementPlanner.AutoBind(E.Store, Builtin, Now); }
            Svc = new ClassificationService(Engine("tr"), new ClassificationContext { EgStore = _ => null, Exe = new LogitechExe() });
        }
        public string Url(string name, string url, string? dir = null) => ShortcutTests.Mk(dir ?? E.Desktop, name, $"[InternetShortcut]\r\nURL={url}\r\n");
        public List<ClassifiedShortcut> Rescan()
        {
            var scan = E.Scanner.Scan(E.Locations()); E.Sync.Apply(scan);
            return Classified = Svc.ClassifyAll(scan.Items).ToList();
        }
        public OrganizationPlan Plan(PlanOptions? o = null, bool demo = true)
        {
            Rescan();
            return PlanBuilder.Build(E.Store, E.Desktop, Classified, new PlacementPlanner(E.Store, true, demo), o ?? new PlanOptions());
        }
        public void Dispose() => E.Dispose();
    }

    public static void Register()
    {
        // ---------------- desktop.ini ----------------
        Add("desktop.ini: reads UTF-16 (BOM and none), UTF-8 BOM and legacy ANSI; writes UTF-16 LE with BOM", () =>
        {
            const string text = "[.ShellClassInfo]\r\nLocalizedResourceName=Oyunlar\r\n";
            foreach (var bytes in new[] { [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)], Encoding.Unicode.GetBytes(text), [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)], Encoding.UTF8.GetBytes(text) })
                Eq("Oyunlar", DesktopIni.Parse(bytes).Get(".ShellClassInfo", "LocalizedResourceName"));
            var written = DesktopIni.Parse(Encoding.Latin1.GetBytes(text)).ToBytes();
            Eq((byte)0xFF, written[0]); Eq((byte)0xFE, written[1]);
            Eq("Oyunlar", DesktopIni.Parse(written).Get(".SHELLCLASSINFO", "localizedresourcename"));   // case-insensitive
        });

        Add("desktop.ini: Turkish text survives in every encoding (UTF-8 without BOM, Windows-1254 ANSI, UTF-16)", () =>
        {
            const string text = "[.ShellClassInfo]\r\nLocalizedResourceName=Oyunlarım ve şifreler\r\n";
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var cp1254 = Encoding.GetEncoding(1254);
            foreach (var (bytes, ansi) in new[] { (Encoding.UTF8.GetBytes(text), (Encoding?)null), (cp1254.GetBytes(text), cp1254), (Encoding.Unicode.GetBytes(text), null) })
                Eq("Oyunlarım ve şifreler", DesktopIni.Parse(bytes, ansi).Get(".ShellClassInfo", "LocalizedResourceName"));
            var roundTrip = DesktopIni.Parse(DesktopIni.Parse(cp1254.GetBytes(text), cp1254).ToBytes());
            Eq("Oyunlarım ve şifreler", roundTrip.Get(".ShellClassInfo", "LocalizedResourceName"));   // after we rewrite the file as UTF-16, nothing is garbled
        });

        Add("desktop.ini: setting a key keeps every other line; removing the last key leaves no keys", () =>
        {
            var ini = DesktopIni.Parse(Encoding.Latin1.GetBytes("; my note\r\n[.ShellClassInfo]\r\nInfoTip=Hello\r\nIconFile=old.ico\r\n[ViewState]\r\nMode=4\r\n"));
            ini.Set(".ShellClassInfo", "IconResource", "x.ico,0");
            ini.Set(".ShellClassInfo", "InfoTip", "Changed");
            ini.Set("NewSection", "A", "1");
            var back = DesktopIni.Parse(ini.ToBytes());
            Eq("x.ico,0", back.Get(".ShellClassInfo", "IconResource")); Eq("Changed", back.Get(".ShellClassInfo", "InfoTip"));
            Eq("old.ico", back.Get(".ShellClassInfo", "IconFile")); Eq("4", back.Get("ViewState", "Mode")); Eq("1", back.Get("NewSection", "A"));
            True(Encoding.Unicode.GetString(ini.ToBytes()).Contains("; my note"), "comment preserved");
            var only = DesktopIni.Empty(); only.Set(".ShellClassInfo", "IconResource", "a.ico,0");
            True(only.HasKeys); True(only.Remove(".ShellClassInfo", "IconResource")); True(!only.HasKeys); True(!only.Remove(".ShellClassInfo", "Nope"));
        });

        // ---------------- folder icon service ----------------
        Add("folder icon: icon lives inside the folder, desktop.ini refers to it by a RELATIVE path, Explorer is notified", () =>
        {
            var folder = Path.Combine(Tmp.Dir(), "Steam"); Directory.CreateDirectory(folder);
            var n = new CountingNotifier(); var svc = new FolderIconService(n);
            var name = svc.Apply(folder, Ico(255, 0, 0));
            True(name.StartsWith("veyraui-icon-") && name.EndsWith(".ico"), name);
            True(File.Exists(Path.Combine(folder, name)), "icon file is in the folder");
            var st = svc.Inspect(folder);
            True(st.HasVeyraUIIcon && st.IniPresent, "inspect");
            Eq(name + ",0", st.IniIconResource);
            True(!st.IniIconResource!.Contains('\\') && !st.IniIconResource.Contains(':') && !st.IniIconResource.Contains('/'), "relative: survives USB / another PC");
            Eq(1, n.Calls); Eq(folder, n.Folders[0]);
            Eq(256, IcoDecoder.DecodeLargest(File.ReadAllBytes(Path.Combine(folder, name))).Width);
        });

        Add("folder icon: a new logo gets a NEW file name (Explorer cache), the old icon file is removed, same logo is idempotent", () =>
        {
            var folder = Tmp.Dir(); var svc = new FolderIconService(new NullShellNotifier());
            var a = svc.Apply(folder, Ico(255, 0, 0)); var again = svc.Apply(folder, Ico(255, 0, 0));
            Eq(a, again);
            var b = svc.Apply(folder, Ico(0, 0, 255));
            True(a != b, "content hash changes the name");
            Eq(1, Directory.GetFiles(folder, "veyraui-icon-*.ico").Length); True(File.Exists(Path.Combine(folder, b)));
            Eq(b + ",0", svc.Inspect(folder).IniIconResource);
        });

        Add("folder icon: an existing desktop.ini is merged, never replaced; removal only takes back what VeyraUI added", () =>
        {
            var folder = Tmp.Dir(); var svc = new FolderIconService(new NullShellNotifier());
            File.WriteAllBytes(Path.Combine(folder, "desktop.ini"), Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("[.ShellClassInfo]\r\nLocalizedResourceName=Oyunlarım\r\nInfoTip=Benim\r\n")).ToArray());
            svc.Apply(folder, Ico(1, 2, 3));
            var ini = DesktopIni.Parse(File.ReadAllBytes(Path.Combine(folder, "desktop.ini")));
            Eq("Oyunlarım", ini.Get(".ShellClassInfo", "LocalizedResourceName")); Eq("Benim", ini.Get(".ShellClassInfo", "InfoTip")); True(ini.Get(".ShellClassInfo", "IconResource") != null);
            True(svc.Remove(folder));
            var after = DesktopIni.Parse(File.ReadAllBytes(Path.Combine(folder, "desktop.ini")));
            Eq("Oyunlarım", after.Get(".ShellClassInfo", "LocalizedResourceName")); Eq(null, after.Get(".ShellClassInfo", "IconResource"));
            Eq(0, Directory.GetFiles(folder, "veyraui-icon-*.ico").Length);
            True(!svc.Remove(folder), "nothing left to remove");
        });

        Add("folder icon: removal deletes desktop.ini when it was VeyraUI's only content; a user's own icon setting is left alone", () =>
        {
            var folder = Tmp.Dir(); var svc = new FolderIconService(new NullShellNotifier());
            svc.Apply(folder, Ico(9, 9, 9)); True(svc.Remove(folder)); True(!File.Exists(Path.Combine(folder, "desktop.ini")));

            var mine = Tmp.Dir();
            File.WriteAllText(Path.Combine(mine, "desktop.ini"), "[.ShellClassInfo]\r\nIconResource=C:\\mine\\my.ico,0\r\n");
            File.WriteAllBytes(Path.Combine(mine, "my.ico"), [1, 2, 3]);
            True(!svc.Remove(mine), "not ours");
            True(File.ReadAllText(Path.Combine(mine, "desktop.ini")).Contains("my.ico") && File.Exists(Path.Combine(mine, "my.ico")));
        });

        // ---------------- assets + manager ----------------
        Add("assets: stored once per content, verified on read, database values cannot escape the folder", () =>
        {
            using var s = SqliteStore.OpenInMemory(); var root = Path.Combine(Tmp.Dir(), "assets");
            var store = new AssetStore(root, s);
            var a1 = store.Add(LogoPng(1, 2, 3), "logo", "Steam Logo.PNG"); var a2 = store.Add(LogoPng(1, 2, 3), "logo", "other.png");
            Eq(a1.Id, a2.Id); Eq(1, s.Assets.List().Count); True(a1.FileName.EndsWith(".png"));
            Eq(LogoPng(1, 2, 3).Length, store.Read(a1).Length);
            File.WriteAllBytes(Path.Combine(root, a1.FileName), [0, 0, 0]);
            Throws<InvalidDataException>(() => store.Read(a1));
            Throws<FileNotFoundException>(() => store.Read(a1 with { FileName = "../../etc/passwd" }));   // only the file name part is ever used
            True(store.Add([1, 2, 3, 4], "logo", "evil.exe;rm").FileName.EndsWith(".bin"), "odd extensions are neutralised");
        });

        Add("icon manager: set logo → asset + folder link + icon on disk; folder not on disk yet → stored, applied later; SVG refused with nothing stored", () =>
        {
            using var s = SqliteStore.OpenInMemory(); var root = Tmp.Dir(); var desktop = Path.Combine(root, "Desktop"); Directory.CreateDirectory(desktop);
            var f = new FolderService(s); var steam = f.Create(null, "Steam"); var later = f.Create(null, "Later");
            Directory.CreateDirectory(Path.Combine(desktop, "Steam"));
            var mgr = new FolderIconManager(s, new AssetStore(Path.Combine(root, "assets"), s), new FolderIconService(new NullShellNotifier()), desktop);

            True(mgr.SetFromImage(steam.Id, LogoPng(10, 20, 30), "steam.png", FolderIconStyle.BadgeOnFolder), "applied on disk");
            True(s.Folders.Get(steam.Id)!.IconAssetId != null);
            Eq(1, Directory.GetFiles(Path.Combine(desktop, "Steam"), "veyraui-icon-*.ico").Length);

            True(!mgr.SetFromImage(later.Id, LogoPng(1, 1, 1), "l.png", FolderIconStyle.LogoOnly), "no folder on disk → not applied");
            True(!Directory.Exists(Path.Combine(desktop, "Later")), "the manager never creates folders itself");
            True(s.Folders.Get(later.Id)!.IconAssetId != null, "but the logo is remembered");

            var before = s.Assets.List().Count;
            Throws<NotSupportedException>(() => mgr.SetFromImage(steam.Id, Encoding.UTF8.GetBytes("<svg/>"), "x.svg", FolderIconStyle.BadgeOnFolder));
            Throws<InvalidDataException>(() => mgr.SetFromImage(steam.Id, [1, 2, 3], "x.png", FolderIconStyle.BadgeOnFolder));
            Eq(before, s.Assets.List().Count);
            ThrowsVeyraUI(VeyraUIError.FolderNotFound, () => mgr.SetFromImage(999, LogoPng(1, 1, 1), "a.png", FolderIconStyle.LogoOnly));
        });

        Add("icon manager: repair rebuilds icons from the stored originals and reports what it cannot do", () =>
        {
            using var s = SqliteStore.OpenInMemory(); var root = Tmp.Dir(); var desktop = Path.Combine(root, "Desktop"); Directory.CreateDirectory(desktop);
            var f = new FolderService(s); var a = f.Create(null, "A"); var b = f.Create(null, "B"); var c = f.Create(null, "C");
            Directory.CreateDirectory(Path.Combine(desktop, "A")); Directory.CreateDirectory(Path.Combine(desktop, "B"));
            var assets = new AssetStore(Path.Combine(root, "assets"), s);
            var mgr = new FolderIconManager(s, assets, new FolderIconService(new NullShellNotifier()), desktop);
            mgr.SetFromImage(a.Id, LogoPng(5, 5, 5), "a.png", FolderIconStyle.BadgeOnFolder);
            mgr.SetFromImage(b.Id, LogoPng(6, 6, 6), "b.png", FolderIconStyle.BadgeOnFolder);
            mgr.SetFromImage(c.Id, LogoPng(7, 7, 7), "c.png", FolderIconStyle.BadgeOnFolder);          // C has no folder on disk

            foreach (var file in Directory.GetFiles(desktop, "*", SearchOption.AllDirectories)) File.Delete(file);   // simulate: icons lost (copied to another PC without hidden files)
            var r = mgr.Repair(FolderIconStyle.BadgeOnFolder);
            Eq(2, r.Applied); Eq(1, r.SkippedNoFolderOnDisk); Eq(0, r.Failures.Count);
            Eq(1, Directory.GetFiles(Path.Combine(desktop, "A"), "veyraui-icon-*.ico").Length);

            File.WriteAllBytes(Path.Combine(root, "assets", s.Assets.Get(s.Folders.Get(b.Id)!.IconAssetId!.Value)!.FileName), [9, 9, 9]);   // damage B's stored logo
            var r2 = mgr.Repair(FolderIconStyle.BadgeOnFolder);
            Eq(1, r2.Failures.Count); True(r2.Failures[0].StartsWith("B"));
            Eq(1, r2.Applied);
        });

        Add("icon manager: clear removes the icon file and the link; folder icon asset can be set through FolderService", () =>
        {
            using var s = SqliteStore.OpenInMemory(); var root = Tmp.Dir(); var desktop = Path.Combine(root, "Desktop"); Directory.CreateDirectory(Path.Combine(desktop, "A"));
            var f = new FolderService(s); var a = f.Create(null, "A");
            var mgr = new FolderIconManager(s, new AssetStore(Path.Combine(root, "assets"), s), new FolderIconService(new NullShellNotifier()), desktop);
            mgr.SetFromImage(a.Id, LogoPng(1, 2, 3), "a.png", FolderIconStyle.BadgeOnFolder);
            mgr.Clear(a.Id);
            Eq(null, s.Folders.Get(a.Id)!.IconAssetId); Eq(0, Directory.GetFiles(Path.Combine(desktop, "A"), "veyraui-icon-*.ico").Length);
            ThrowsVeyraUI(VeyraUIError.InvalidName, () => f.SetIcon(a.Id, 12345));
            Eq(null, f.SetIcon(a.Id, null).IconAssetId);
        });

        // ---------------- plan ----------------
        Add("plan: Steam games are grouped into Oyunlar/Steam, folders to create are listed, everything else is explained", () =>
        {
            using var t = new Setup();
            for (var i = 1; i <= 3; i++) t.Url($"Game {i}.url", $"steam://rungameid/{i}");
            t.E.Lnk("Photoshop.lnk", @"C:\Program Files\Adobe\Photoshop.exe");
            t.E.Lnk("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe");                     // launcher → user must choose
            t.E.Lnk("Mystery.lnk", @"C:\mystery\m.exe");                                          // unknown
            t.E.Lnk("Shared.lnk", @"C:\Program Files\Adobe\Photoshop.exe", t.E.Public);          // shared desktop
            var plan = t.Plan();
            var steam = plan.Groups.Single(g => string.Join("/", g.DestPath) == "Oyunlar/Steam");
            Eq(3, steam.Count); Eq("Steam oyunu", steam.Label);
            Eq("program", plan.Groups.Single(g => g.DestPath.SequenceEqual(new[] { "Programlar", "Adobe" })).Label);
            True(plan.Moves.Any(m => m.FileName == "Photoshop.lnk" && string.Join("/", m.DestPath) == "Programlar/Adobe"));
            Eq(4, plan.Moves.Count);
            True(plan.FoldersToCreate.Any(f => string.Join("/", f) == "Oyunlar") && plan.FoldersToCreate.Any(f => string.Join("/", f) == "Oyunlar/Steam"));
            True(plan.FoldersToCreate.Select(f => f.Count).SequenceEqual(plan.FoldersToCreate.Select(f => f.Count).OrderBy(x => x)), "parents before children");
            Eq(SkipReason.NeedsChoice, plan.Skipped.Single(s => s.FileName == "Steam.lnk").Reason);
            Eq(SkipReason.Unknown, plan.Skipped.Single(s => s.FileName == "Mystery.lnk").Reason);
            Eq(SkipReason.Shared, plan.Skipped.Single(s => s.FileName == "Shared.lnk").Reason);
        });

        Add("plan: confidence level is respected, already-placed and clashing shortcuts are skipped", () =>
        {
            using var t = new Setup();
            t.E.Lnk("Tool.lnk", @"C:\Program Files\Some\tool.exe");
            ShortcutTests.Mk(t.E.Desktop, "Some Tool.lnk", @"C:\Program Files\Some\tool.exe|--x");
            t.Url("A.url", "steam://rungameid/1");
            t.Url("B.url", "steam://rungameid/2");
            ShortcutTests.Mk(Path.Combine(t.E.Desktop, "Oyunlar", "Steam"), "B.url", "[InternetShortcut]\r\nURL=steam://rungameid/2\r\n");   // clash at the destination
            var plan = t.Plan();
            True(plan.Skipped.Any(s => s.FileName == "B.url" && s.Reason == SkipReason.Conflict), "the desktop B.url clashes with the one already in Oyunlar/Steam");
            True(plan.Skipped.Any(s => s.FileName == "B.url" && s.Reason == SkipReason.AlreadyPlaced), "and the one inside the folder is already placed");
            True(plan.Moves.Any(m => m.FileName == "A.url"));
            var first = t.E.Mover.Move(plan.Moves.Where(m => m.FileName == "A.url").Select(m => new MoveRequest(m.ShortcutId, m.FolderId!.Value)).ToList(), "x");
            Eq(1, first.Moved);
            var again = t.Plan();
            True(again.Skipped.Any(s => s.FileName == "A.url" && s.Reason == SkipReason.AlreadyPlaced) || !again.Moves.Any(m => m.FileName == "A.url"), "no second move of the same shortcut");
        });

        Add("plan: medium-confidence items are only planned when the user asks for them (--min-level medium)", () =>
        {
            using var t = new Setup();
            new FolderService(t.E.Store).Create(null, "Logitech"); PlacementPlanner.AutoBind(t.E.Store, Builtin, Now);
            t.E.Lnk("Logitech G HUB.lnk", @"C:\Program Files\LGHUB\lghub_agent.exe");
            var strict = t.Plan();
            True(t.Classified.Single().Result.Level == ConfidenceLevel.Medium, "test setup: this shortcut is medium confidence (" + t.Classified.Single().Result.Level + ")");
            Eq(SkipReason.LowConfidence, strict.Skipped.Single().Reason); Eq(0, strict.Moves.Count);
            var loose = t.Plan(new PlanOptions(ConfidenceLevel.Medium));
            Eq(1, loose.Moves.Count); Eq("Logitech", string.Join("/", loose.Moves[0].DestPath)); Eq(ConfidenceLevel.Medium, loose.Moves[0].Level);
        });

        Add("bindings: the user can choose where launchers / a category / a publisher go; folders are created as needed and replaced bindings do not pile up", () =>
        {
            using var t = new Setup();
            t.E.Lnk("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe"); t.E.Lnk("Spotify.lnk", @"C:\Spotify\Spotify.exe");
            Eq(SkipReason.NeedsChoice, t.Plan().Skipped.Single(s => s.FileName == "Steam.lnk").Reason);

            var b = BindingService.Set(t.E.Store, "launchers", null, ["Oyunlar", "Başlatıcılar"], Now);
            True(t.E.Store.Folders.List().Any(f => f.Name == "Başlatıcılar"), "folder node created under the existing Oyunlar");
            Eq(FolderTemplates.Default(true).NodeCount + 1, t.E.Store.Folders.List().Count);
            Eq("Oyunlar/Başlatıcılar", string.Join("/", t.Plan().Moves.Single(m => m.FileName == "Steam.lnk").DestPath));

            BindingService.Set(t.E.Store, "launchers", null, ["Oyunlar", "Steam"], Now);          // choose again: replaces, never duplicates
            Eq(1, t.E.Store.FolderBindings.List().Count(x => x.EntityKey == BindingKinds.SpecialLaunchers));
            Eq("Oyunlar/Steam", string.Join("/", t.Plan().Moves.Single(m => m.FileName == "Steam.lnk").DestPath));

            BindingService.Set(t.E.Store, "category", "Medya", ["Programlar", "Medya"], Now);
            Eq("Programlar/Medya", string.Join("/", t.Plan().Moves.Single(m => m.FileName == "Spotify.lnk").DestPath));
            Throws<ArgumentException>(() => BindingService.Set(t.E.Store, "nonsense", "x", ["A"], Now));
            Throws<ArgumentException>(() => BindingService.Set(t.E.Store, "category", null, ["A"], Now));
            Throws<ArgumentException>(() => BindingService.Set(t.E.Store, "category", "Ofis", [], Now));
        });

        Add("plan: demos get a proposed 'Demolar' subfolder (or stay in Steam when new subfolders are declined)", () =>
        {
            using var t = new Setup();
            t.Url("Bakery Simulator Demo.url", "steam://rungameid/5"); t.Url("Real Game.url", "steam://rungameid/6");
            var plan = t.Plan();
            var demo = plan.Moves.Single(m => m.FileName.StartsWith("Bakery"));
            Eq("Oyunlar/Steam/Demolar", string.Join("/", demo.DestPath)); Eq("Demolar", demo.NewSubfolderName); Eq("Steam demosu", demo.Label);
            Eq("Oyunlar/Steam", string.Join("/", plan.Moves.Single(m => m.FileName.StartsWith("Real")).DestPath));
            var no = t.Plan(new PlanOptions(ConfidenceLevel.High, AcceptNewSubfolders: false));
            Eq("Oyunlar/Steam", string.Join("/", no.Moves.Single(m => m.FileName.StartsWith("Bakery")).DestPath));
            var off = t.Plan(demo: false);
            Eq("Oyunlar/Steam", string.Join("/", off.Moves.Single(m => m.FileName.StartsWith("Bakery")).DestPath));
        });

        Add("plan: the plan id is stable for the same plan, independent of order, and changes when anything changes", () =>
        {
            using var t = new Setup();
            t.Url("A.url", "steam://rungameid/1"); t.Url("B.url", "steam://rungameid/2");
            var p1 = t.Plan(); var p2 = t.Plan();
            Eq(p1.PlanId, p2.PlanId); Eq(12, p1.PlanId.Length);
            t.Url("C.url", "steam://rungameid/3");
            True(t.Plan().PlanId != p1.PlanId, "new shortcut → new plan id");
            Eq(0, new Setup(template: false).Plan().Moves.Count);
        });

        Add("plan: preview text and the notification question are exact", () =>
        {
            using var t = new Setup();
            for (var i = 1; i <= 8; i++) t.Url($"G{i}.url", $"steam://rungameid/{i}");
            t.E.Lnk("Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe"); t.E.Lnk("X.lnk", @"C:\x\x.exe");
            var plan = t.Plan();
            Eq("8 Steam oyunu tespit edildi. Bunları Oyunlar/Steam klasörüne taşımak ister misin?", PlanFormatter.Question(plan.Groups[0], "tr"));
            Eq("8 Steam game found. Move them to Oyunlar/Steam?", PlanFormatter.Question(t.Plan(new PlanOptions(ConfidenceLevel.High, true, "en")).Groups[0], "en"));
            var text = string.Join("\n", PlanFormatter.Format(plan, "tr"));
            True(text.Contains("8 Steam oyunu  →  Oyunlar/Steam") && text.Contains("Masaüstünde oluşturulacak klasörler") && text.Contains("Dokunulmayacaklar") && text.Contains("Steam.lnk"), text);
        });

        Add("plan executor: moves everything, creates the demo subfolder, the next plan is empty, and one undo restores it all", () =>
        {
            using var t = new Setup();
            var a = t.Url("Real.url", "steam://rungameid/1"); var d = t.Url("Cool Demo.url", "steam://rungameid/2");
            var ps = t.E.Lnk("Photoshop.lnk", @"C:\Program Files\Adobe\Photoshop.exe");
            var plan = t.Plan();
            var res = new PlanExecutor(t.E.Store, t.E.Mover).Execute(plan, "plan " + plan.PlanId);
            Eq(3, res.Outcome.Moved); Eq(0, res.Outcome.Failed); Eq(1, res.SubfoldersCreated);
            True(File.Exists(Path.Combine(t.E.Desktop, "Oyunlar", "Steam", "Demolar", "Cool Demo.url")) && File.Exists(Path.Combine(t.E.Desktop, "Programlar", "Adobe", "Photoshop.lnk")));
            True(t.E.Store.Folders.List().Any(f => f.Name == "Demolar"), "subfolder exists in the database too");
            Eq(0, t.Plan().Moves.Count);
            t.E.Mover.Undo(res.Outcome.BatchId);
            True(File.Exists(a) && File.Exists(d) && File.Exists(ps), "all files back on the desktop");
            True(!Directory.Exists(Path.Combine(t.E.Desktop, "Oyunlar")) && !Directory.Exists(Path.Combine(t.E.Desktop, "Programlar")), "created folders removed again");
        });

        Add("plan executor: a subfolder that ends up unused is not left behind in the database", () =>
        {
            using var t = new Setup();
            t.Url("Cool Demo.url", "steam://rungameid/2");
            var plan = t.Plan();
            ShortcutTests.Mk(Path.Combine(t.E.Desktop, "Oyunlar", "Steam", "Demolar"), "Cool Demo.url", "something else");   // appears after the plan was shown
            var res = new PlanExecutor(t.E.Store, t.E.Mover).Execute(plan, "x");
            Eq(0, res.Outcome.Moved); Eq(1, res.Outcome.Failed);
            True(!t.E.Store.Folders.List().Any(f => f.Name == "Demolar"), "unused subfolder removed");
        });

        // ---------------- folders on disk, backup ----------------
        Add("directories: created ones are tracked, existing ones adopted, files in the way reported; undo removes only empty created ones", () =>
        {
            var root = Tmp.Dir(); var mover = new SafeMover(Path.Combine(root, "j"));
            Directory.CreateDirectory(Path.Combine(root, "Existing"));
            File.WriteAllText(Path.Combine(root, "Clash"), "i am a file");
            var r = mover.CreateDirectories([Path.Combine(root, "New", "Sub"), Path.Combine(root, "Existing"), Path.Combine(root, "Clash"), Path.Combine(root, "Other")], "t");
            Eq(2, r.Created.Count); Eq(1, r.AlreadyThere.Count); Eq(1, r.Conflicts.Count);
            File.WriteAllText(Path.Combine(root, "New", "Sub", "user-file.txt"), "keep me");
            mover.Undo(r.Batch.Id);
            True(Directory.Exists(Path.Combine(root, "Existing")), "adopted folder is never removed");
            True(!Directory.Exists(Path.Combine(root, "Other")), "empty created folder removed");
            True(File.Exists(Path.Combine(root, "New", "Sub", "user-file.txt")), "folder with content is kept");
        });

        Add("materialize: the folder tree becomes real folders, repeating is harmless, undo cleans up", () =>
        {
            using var t = new Setup();
            var r = FolderMaterializer.Materialize(t.E.Store, t.E.Journal, t.E.Desktop);
            Eq(FolderTemplates.Default(true).NodeCount, r.Created.Count);   // every node, created one by one
            True(Directory.Exists(Path.Combine(t.E.Desktop, "Oyunlar", "Steam")) && Directory.Exists(Path.Combine(t.E.Desktop, "Programlar", "Yardımcı araçlar")));
            var again = FolderMaterializer.Materialize(t.E.Store, t.E.Journal, t.E.Desktop);
            Eq(0, again.Created.Count); Eq(FolderTemplates.Default(true).NodeCount, again.AlreadyThere.Count);
            t.E.Journal.Undo(r.Batch.Id);
            True(!Directory.Exists(Path.Combine(t.E.Desktop, "Oyunlar")), "all created folders removed (they were empty)");
        });

        Add("backup: a full desktop snapshot holds every present shortcut and restores deleted ones without overwriting", () =>
        {
            using var t = new Setup();
            var a = t.E.Lnk("A.lnk", "x|1"); var b = t.E.Lnk("B.lnk", "y|2"); t.Rescan();
            var m = DesktopBackup.CreateFull(t.E.Store, t.E.Backup);
            Eq(2, m.Entries.Count);
            File.Delete(a); File.WriteAllText(b, "changed");
            var r = t.E.Backup.Restore(m.Id);
            Eq(1, r.Restored); Eq(1, r.SkippedExisting); Eq("x|1", File.ReadAllText(a)); Eq("changed", File.ReadAllText(b));
        });
    }
}

public static class RelocatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    // a desktop where two Steam games have already been moved into Oyunlar/Steam
    private static (Env E, List<long> Ids) Moved()
    {
        var e = new Env();
        e.Folders.ApplyTemplate(FolderTemplates.Default(true));
        foreach (var n in new[] { "A", "B" }) ShortcutTests.Mk(e.Desktop, n + ".url", $"[InternetShortcut]\r\nURL=steam://rungameid/{n[0]}\r\n");
        var svc = new ClassificationService(RecognitionTests.Engine("tr"), new ClassificationContext { EgStore = _ => null });
        e.Sync.Apply(e.Scanner.Scan(e.Locations()));
        var steam = e.Folders.FindByPath(["Oyunlar", "Steam"])!;
        var ids = e.Store.Shortcuts.List().Select(s => s.Id).ToList();
        e.Mover.Move(ids.Select(i => new MoveRequest(i, steam.Id)).ToList(), "setup");
        return (e, ids);
    }

    public static void Register()
    {
        T.Add("relocator: renaming a folder that exists on disk renames the real folder and keeps every stored shortcut path correct", () =>
        {
            var (e, ids) = Moved(); using var _e = e;
            var rel = new FolderRelocator(e.Store, e.Desktop);
            var oyunlar = e.Folders.FindByPath(["Oyunlar"])!;
            rel.Rename(oyunlar.Id, "Games");
            T.True(Directory.Exists(Path.Combine(e.Desktop, "Games", "Steam")) && !Directory.Exists(Path.Combine(e.Desktop, "Oyunlar")), "real folder renamed");
            T.True(File.Exists(Path.Combine(e.Desktop, "Games", "Steam", "A.url")));
            T.True(e.Store.Shortcuts.List().All(s => s.Path.Contains("Games")), "stored paths follow");
            var r = e.Sync.Apply(e.Scanner.Scan(e.Locations()));                       // the next scan agrees with the database
            T.Eq(0, r.Added); T.Eq(0, r.MarkedMissing); T.Eq(0, r.Relocated);
        });

        T.Add("relocator: case-only rename works, name clashes on disk are refused and change nothing", () =>
        {
            var (e, _) = Moved(); using var _e = e;
            var rel = new FolderRelocator(e.Store, e.Desktop);
            var steam = e.Folders.FindByPath(["Oyunlar", "Steam"])!;
            rel.Rename(steam.Id, "STEAM");
            T.True(Directory.GetDirectories(Path.Combine(e.Desktop, "Oyunlar")).Any(d => Path.GetFileName(d) == "STEAM"), "case change applied on disk");
            Directory.CreateDirectory(Path.Combine(e.Desktop, "Oyunlar", "Taken"));
            var other = e.Folders.Create(e.Folders.FindByPath(["Oyunlar"])!.Id, "Free");
            Directory.CreateDirectory(Path.Combine(e.Desktop, "Oyunlar", "Free"));      // exists on disk, so renaming it onto "Taken" would clash
            T.ThrowsVeyraUI(VeyraUIError.DuplicateName, () => rel.Rename(other.Id, "Taken"));
            T.Eq("Free", e.Store.Folders.Get(other.Id)!.Name);
        });

        T.Add("relocator: moving a folder moves the real folder with everything inside and updates paths", () =>
        {
            var (e, _) = Moved(); using var _e = e;
            var rel = new FolderRelocator(e.Store, e.Desktop);
            var steam = e.Folders.FindByPath(["Oyunlar", "Steam"])!; var prog = e.Folders.FindByPath(["Programlar"])!;
            rel.Move(steam.Id, prog.Id);
            T.True(File.Exists(Path.Combine(e.Desktop, "Programlar", "Steam", "B.url")) && !Directory.Exists(Path.Combine(e.Desktop, "Oyunlar", "Steam")));
            var r = e.Sync.Apply(e.Scanner.Scan(e.Locations()));
            T.Eq(0, r.MarkedMissing); T.Eq(0, r.Added);
            T.ThrowsVeyraUI(VeyraUIError.CycleDetected, () => rel.Move(prog.Id, steam.Id));
        });

        T.Add("relocator: folders that are not on disk change in the database only", () =>
        {
            using var e = new Env(); e.Folders.ApplyTemplate(FolderTemplates.Default(true));
            var rel = new FolderRelocator(e.Store, e.Desktop);
            var kisisel = e.Folders.FindByPath(["Kişisel"])!;
            rel.Rename(kisisel.Id, "Özel");
            T.Eq("Özel", e.Store.Folders.Get(kisisel.Id)!.Name); T.True(!Directory.Exists(Path.Combine(e.Desktop, "Özel")));
        });

        T.Add("relocator: delete removes an icon-only real folder, keeps one with the user's own files, refuses a non-empty node", () =>
        {
            var (e, _) = Moved(); using var _e = e;
            var rel = new FolderRelocator(e.Store, e.Desktop);
            T.ThrowsVeyraUI(VeyraUIError.FolderNotEmpty, () => rel.Delete(e.Folders.FindByPath(["Oyunlar", "Steam"])!.Id));

            var epic = e.Folders.FindByPath(["Oyunlar", "Epic Games"])!;
            var epicDir = Path.Combine(e.Desktop, "Oyunlar", "Epic Games"); Directory.CreateDirectory(epicDir);
            new FolderIconService(new NullShellNotifier()).Apply(epicDir, FolderIconRenderer.BuildIco(null, FolderIconStyle.BadgeOnFolder));
            var res = rel.Delete(epic.Id);
            T.True(res.DiskFolderRemoved && !Directory.Exists(epicDir), "icon-only folder removed");

            var ubi = e.Folders.FindByPath(["Oyunlar", "Ubisoft Connect"])!;
            var ubiDir = Path.Combine(e.Desktop, "Oyunlar", "Ubisoft Connect"); Directory.CreateDirectory(ubiDir);
            File.WriteAllText(Path.Combine(ubiDir, "my-notes.txt"), "keep");
            var res2 = rel.Delete(ubi.Id);
            T.True(res2.DiskFolderKept && File.Exists(Path.Combine(ubiDir, "my-notes.txt")), "user's file survives");
            T.True(e.Store.Folders.Get(ubi.Id) == null, "node is gone from the database");
        });
    }
}
