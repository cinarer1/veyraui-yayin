using System.Text.Json;
using System.Text.Json.Serialization;
using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public sealed class Env : IDisposable
{
    public string Root = Tmp.Dir();
    public string Desktop, Public, Data;
    public SqliteStore Store = SqliteStore.OpenInMemory();
    public FolderService Folders;
    public SafeMover Journal;
    public BackupService Backup;
    public ShortcutMover Mover;
    public ShortcutSync Sync;
    public ShortcutScanner Scanner = new(new FakeReader(), _ => true);

    public Env()
    {
        Desktop = Path.Combine(Root, "Desktop"); Public = Path.Combine(Root, "Public"); Data = Path.Combine(Root, "Data");
        Directory.CreateDirectory(Desktop);
        Folders = new FolderService(Store);
        Journal = new SafeMover(Path.Combine(Data, "Journal"));
        Backup = new BackupService(Path.Combine(Data, "Backups"));
        Mover = new ShortcutMover(Store, Journal, Backup, Desktop);
        Sync = new ShortcutSync(Store);
    }

    public string Lnk(string name, string content = @"C:\Games\a.exe", string? dir = null) => ShortcutTests.Mk(dir ?? Desktop, name, content);

    public IEnumerable<ScanLocation> Locations()
    {
        yield return new ScanLocation(ShortcutLocations.UserDesktop, Desktop);
        if (Directory.Exists(Public)) yield return new ScanLocation(ShortcutLocations.PublicDesktop, Public, IsShared: true);
        foreach (var root in Store.Folders.Children(null))
            yield return new ScanLocation(ShortcutLocations.Managed, Path.Combine(Desktop, root.Name), Recursive: true);
    }

    public SyncSummary Rescan() => Sync.Apply(Scanner.Scan(Locations()));
    public ShortcutRecord Rec(string fileName) => Store.Shortcuts.List().Single(r => r.FileName == fileName);
    public void Dispose() => Store.Dispose();
}

public static class MoverTests
{
    public static void Register()
    {
        Add("mover: end-to-end move → database follows disk → rescan is consistent", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk", @"C:\a.exe|-x"); var b = e.Lnk("B.lnk", @"C:\b.exe");
            e.Rescan();
            var games = e.Folders.Create(null, "Oyunlar"); var steam = e.Folders.Create(games.Id, "Steam");
            var hashA = SafeMover.HashFile(a);

            var o = e.Mover.Move([new(e.Rec("A.lnk").Id, steam.Id), new(e.Rec("B.lnk").Id, steam.Id)], "Steam oyunları");
            Eq(2, o.Moved); Eq(0, o.Failed);

            var destA = Path.Combine(e.Desktop, "Oyunlar", "Steam", "A.lnk");
            True(!File.Exists(a) && File.Exists(destA), "file moved");
            Eq(hashA, SafeMover.HashFile(destA), "bytes identical");
            var ra = e.Rec("A.lnk");
            Eq(destA, ra.Path); Eq(steam.Id, ra.FolderId); Eq(ShortcutLocations.Managed, ra.Location);

            var snap = e.Backup.Load(o.BackupId!)!;
            Eq(2, snap.Entries.Count);
            True(File.Exists(a) == false && snap.Entries.Any(x => x.OriginalPath == a), "backup knows the original path");

            var re = e.Rescan();                                           // physical state == database state
            Eq(0, re.Added); Eq(0, re.MarkedMissing); Eq(0, re.Relocated); Eq(2, re.Unchanged);
        });

        Add("mover: undo restores files, database rows and removes the folders it created", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk"); e.Rescan();
            var f = e.Folders.Create(null, "Oyunlar"); var before = e.Rec("A.lnk");
            var o = e.Mover.Move([new(before.Id, f.Id)], "t");
            True(!File.Exists(a));
            e.Mover.Undo(o.BatchId);
            True(File.Exists(a), "file back");
            var after = e.Rec("A.lnk");
            Eq(before.Path, after.Path); Eq(before.Location, after.Location); Eq(null, after.FolderId);
            True(!Directory.Exists(Path.Combine(e.Desktop, "Oyunlar")), "created folder removed");
            Eq(0, e.Rescan().Relocated);
        });

        Add("mover: name collision fails safely, nothing overwritten, database unchanged", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk", "NEW"); e.Rescan();
            var f = e.Folders.Create(null, "Oyunlar");
            e.Lnk("A.lnk", "EXISTING", Path.Combine(e.Desktop, "Oyunlar"));
            var rec = e.Rec("A.lnk");
            var o = e.Mover.Move([new(rec.Id, f.Id)], "t");
            Eq(0, o.Moved); Eq(1, o.Failed);
            Eq("EXISTING", File.ReadAllText(Path.Combine(e.Desktop, "Oyunlar", "A.lnk")));
            Eq("NEW", File.ReadAllText(a));
            Eq(rec, e.Store.Shortcuts.Get(rec.Id)!);
        });

        Add("mover: shared (Public Desktop) shortcuts are refused until elevation is implemented", () =>
        {
            using var e = new Env();
            var p = e.Lnk("Pub.lnk", @"C:\p.exe", e.Public); e.Rescan();
            var f = e.Folders.Create(null, "Programlar");
            var o = e.Mover.Move([new(e.Rec("Pub.lnk").Id, f.Id)], "t");
            Eq(0, o.Moved); Eq(1, o.Skipped); True(File.Exists(p), "untouched");
            True(o.Messages.Any(m => m.Contains("administrator")));
        });

        Add("mover: missing, already-placed, unknown and too-long targets are skipped with a reason", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk"); e.Rescan();
            var f = e.Folders.Create(null, "F");
            var recId = e.Rec("A.lnk").Id;
            e.Mover.Move([new(recId, f.Id)], "first");
            var again = e.Mover.Move([new(recId, f.Id)], "second");
            Eq(1, again.Skipped); Eq(0, again.Moved);

            Eq(1, e.Mover.Move([new(99999, f.Id)], "x").Skipped);

            var b = e.Lnk("B.lnk"); e.Rescan(); File.Delete(b); e.Rescan();
            Eq(1, e.Mover.Move([new(e.Rec("B.lnk").Id, f.Id)], "gone").Skipped);

            var c = e.Lnk("C.lnk"); e.Rescan();
            long? p = null; for (var i = 0; i < 4; i++) p = e.Folders.Create(p, new string((char)('a' + i), 60)).Id;
            var o = e.Mover.Move([new(e.Rec("C.lnk").Id, p!.Value)], "long");
            Eq(1, o.Skipped); True(File.Exists(c));
        });

        Add("mover: a batch with one bad item still moves the good ones", () =>
        {
            using var e = new Env();
            e.Lnk("A.lnk"); e.Lnk("B.lnk"); e.Rescan();
            var f = e.Folders.Create(null, "F");
            e.Lnk("A.lnk", "blocker", Path.Combine(e.Desktop, "F"));
            var o = e.Mover.Move([new(e.Rec("A.lnk").Id, f.Id), new(e.Rec("B.lnk").Id, f.Id)], "t");
            Eq(1, o.Moved); Eq(1, o.Failed);
        });

        Add("mover: a snapshot is taken before every batch and can restore deleted files", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk", "payload"); e.Rescan();
            var f = e.Folders.Create(null, "F");
            var o = e.Mover.Move([new(e.Rec("A.lnk").Id, f.Id)], "t");
            File.Delete(Path.Combine(e.Desktop, "F", "A.lnk"));            // user loses the file entirely
            var r = e.Backup.Restore(o.BackupId!);
            Eq(1, r.Restored);
            Eq("payload", File.ReadAllText(a));
        });

        Add("mover: crash between move and database update is repaired by recovery + reconcile", () =>
        {
            using var e = new Env();
            var a = e.Lnk("A.lnk", "x"); e.Rescan();
            var f = e.Folders.Create(null, "F"); var rec = e.Rec("A.lnk");
            var dst = Path.Combine(e.Desktop, "F", "A.lnk");
            var hash = SafeMover.HashFile(a);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!); File.Move(a, dst);   // the move happened, then the process died
            var crashed = new JournalBatch { Completed = false };
            crashed.Entries.Add(new JournalEntry
            {
                Source = a, Destination = dst, Sha256 = hash,
                Meta = { ["shortcutId"] = rec.Id.ToString(), ["prevLocation"] = rec.Location, ["prevFolderId"] = "", ["newFolderId"] = f.Id.ToString() },
            });
            Directory.CreateDirectory(e.Journal.JournalDir);
            File.WriteAllText(Path.Combine(e.Journal.JournalDir, $"batch-{crashed.Id:N}.json"),
                JsonSerializer.Serialize(crashed, new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }));

            var recovered = e.Journal.RecoverIncomplete();
            Eq(1, recovered.Count);
            foreach (var b in recovered) e.Mover.Reconcile(b);
            var after = e.Rec("A.lnk");
            Eq(dst, after.Path); Eq(f.Id, after.FolderId); Eq(ShortcutLocations.Managed, after.Location);
            // ...and the crashed batch can still be undone cleanly
            e.Mover.Undo(crashed.Id);
            True(File.Exists(a) && !File.Exists(dst));
            Eq(a, e.Rec("A.lnk").Path);
        });

        // ---------- backup ----------
        Add("backup: restore never overwrites and detects tampered copies", () =>
        {
            var d = Tmp.Dir(); var root = Path.Combine(d, "bk");
            var f1 = ShortcutTests.Mk(d, "one.lnk", "1"); var f2 = ShortcutTests.Mk(d, "two.lnk", "2");
            var bs = new BackupService(root);
            var m = bs.Snapshot([f1, f2, Path.Combine(d, "ghost.lnk")], "t");
            Eq(2, m.Entries.Count);
            File.Delete(f1); File.WriteAllText(f2, "changed since");
            var r = bs.Restore(m.Id);
            Eq(1, r.Restored); Eq(1, r.SkippedExisting);
            Eq("1", File.ReadAllText(f1)); Eq("changed since", File.ReadAllText(f2));
            File.WriteAllText(Directory.GetFiles(Path.Combine(root, m.Id, "files"))[0], "tampered");
            File.Delete(f1); File.Delete(f2);
            var r2 = bs.Restore(m.Id);
            Eq(1, r2.Failed);
        });

        Add("backup: listing is newest-first and pruning keeps the newest N", () =>
        {
            var d = Tmp.Dir(); var f = ShortcutTests.Mk(d, "x.lnk", "x");
            var t = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var bs = new BackupService(Path.Combine(d, "bk"), () => t = t.AddMinutes(1));
            var ids = Enumerable.Range(0, 4).Select(_ => bs.Snapshot([f], "t").Id).ToList();
            Eq(ids[3], bs.List()[0].Id);
            Eq(2, bs.Prune(2));
            Eq(2, bs.List().Count); Eq(ids[3], bs.List()[0].Id);
        });

        // ---------- settings / paths ----------
        Add("settings: defaults, round trip, unknown/missing fields, corrupt value, clamping", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var svc = new SettingsService(s);
            var d = svc.Load();
            True(d.AskBeforeMoving && d.SuggestDemoFolder && !d.FirstRunCompleted && d.Theme == ThemeMode.System && d.FolderIconStyle == FolderIconStyle.BadgeOnFolder);
            svc.Save(d with { Theme = ThemeMode.Dark, Language = "tr", FirstRunCompleted = true });
            var back = svc.Load(); Eq(ThemeMode.Dark, back.Theme); Eq("tr", back.Language); True(back.FirstRunCompleted);
            svc.Save(back with { Theme = ThemeMode.Aurora });
            Eq(ThemeMode.Aurora, svc.Load().Theme);

            s.Settings.Set("app.settings", "{\"Theme\":\"Light\",\"SomethingFromTheFuture\":42}");
            var fwd = svc.Load(); Eq(ThemeMode.Light, fwd.Theme); True(fwd.AskBeforeMoving);

            s.Settings.Set("app.settings", "{ not json");
            Eq(ThemeMode.System, svc.Load().Theme);

            svc.Save(d with { ScanIntervalMinutes = 1, Language = "klingon" });
            Eq(5, svc.Load().ScanIntervalMinutes); Eq("auto", svc.Load().Language);
        });

        Add("paths: data folder layout is created under one root", () =>
        {
            var p = new VeyraUIPaths(Path.Combine(Tmp.Dir(), "VeyraUI", "Data")).EnsureCreated();
            foreach (var d in new[] { p.Root, p.DatabaseBackups, p.ShortcutBackups, p.Journal, p.Assets, p.Logs }) True(Directory.Exists(d), d);
            Eq("veyraui.db", Path.GetFileName(p.Database));
        });
    }
}
