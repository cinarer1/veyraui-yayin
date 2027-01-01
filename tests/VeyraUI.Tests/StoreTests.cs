using VeyraUI.Core;
using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class StoreTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 19, 10, 30, 15, 123, TimeSpan.Zero).AddTicks(4567);
    private static readonly int Latest = SchemaMigrations.All.Max(m => m.Version);
    private static SqliteStore Mem() => SqliteStore.OpenInMemory();
    private static Publisher Pub(string n) => new(0, n, Sources.User, null, Now);
    private static FolderNode Folder(long? parent, string n, int order = 0) => new(0, parent, n, order, null, Now);

    private static ShortcutRecord Sc(string path, long? folder = null, string fp = "fp1") => new(0, PathUtil.Key(path), path, path[(path.LastIndexOf((char)92) + 1)..],
        ShortcutKind.Lnk, ShortcutLocations.UserDesktop, false, fp, "C:\\a.exe", "-x", "C:\\", "C:\\a.ico", 2, null, null, folder, ShortcutStatus.Present, Now, Now);

    public static void Register()
    {
        Add("store: fresh database is at the latest schema version", () => { using var s = Mem(); Eq(Latest, s.SchemaVersion); });

        Add("store: publisher CRUD and case/Turkish-insensitive lookup", () =>
        {
            using var s = Mem();
            var v = s.Publishers.Add(Pub("Valve"));
            True(v.Id > 0, "id assigned");
            Eq("Valve", s.Publishers.Get(v.Id)!.Name);
            Eq(v.Id, s.Publishers.FindByName("  vALVE ")!.Id, "lookup");
            s.Publishers.Update(v with { Name = "Valve Corporation" });
            Eq("Valve Corporation", s.Publishers.Get(v.Id)!.Name);
            Eq(1, s.Publishers.List().Count);
            s.Publishers.Delete(v.Id);
            True(s.Publishers.Get(v.Id) == null);
        });

        Add("store: unique name enforced (ADOBE vs Adobe, ı vs i)", () =>
        {
            using var s = Mem();
            s.Publishers.Add(Pub("Adobe"));
            ThrowsStore(StoreError.UniqueViolation, () => s.Publishers.Add(Pub("ADOBE")));
            s.Categories.Add(new Category(0, "Kız", Sources.User, null, Now));
            ThrowsStore(StoreError.UniqueViolation, () => s.Categories.Add(new Category(0, "kiz", Sources.User, null, Now)));
        });

        Add("store: platform and publisher are independent concepts (same name allowed in both)", () =>
        {
            using var s = Mem();
            s.Publishers.Add(Pub("Epic Games"));
            var p = s.Platforms.Add(new Platform(0, "Epic Games", null, Sources.Builtin, null, Now));
            True(p.PublisherId == null, "platform without publisher");
            True(s.Platforms.FindByName("Epic Games") != null && s.Publishers.FindByName("Epic Games") != null);
        });

        Add("store: platform may link to its operator publisher; link is protected", () =>
        {
            using var s = Mem();
            var valve = s.Publishers.Add(Pub("Valve"));
            var steam = s.Platforms.Add(new Platform(0, "Steam", valve.Id, Sources.Builtin, null, Now));
            Eq(valve.Id, s.Platforms.Get(steam.Id)!.PublisherId);
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.Publishers.Delete(valve.Id));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.Platforms.Add(new Platform(0, "Ghost", 9999, Sources.User, null, Now)));
            s.Platforms.Delete(steam.Id);
            s.Publishers.Delete(valve.Id);
        });

        Add("store: app identity is (name, publisher, platform)", () =>
        {
            using var s = Mem();
            var adobe = s.Publishers.Add(Pub("Adobe"));
            var other = s.Publishers.Add(Pub("Other"));
            s.Apps.Add(new AppEntry(0, "Reader", adobe.Id, null, null, Sources.User, null, Now));
            s.Apps.Add(new AppEntry(0, "Reader", other.Id, null, null, Sources.User, null, Now));
            ThrowsStore(StoreError.UniqueViolation, () => s.Apps.Add(new AppEntry(0, "READER", adobe.Id, null, null, Sources.User, null, Now)));
            s.Apps.Add(new AppEntry(0, "Reader", null, null, null, Sources.User, null, Now));
            ThrowsStore(StoreError.UniqueViolation, () => s.Apps.Add(new AppEntry(0, "reader", null, null, null, Sources.User, null, Now)));
            Eq(3, s.Apps.FindByName("reader").Count);
        });

        Add("store: folder siblings unique, including at root level (NULL parent)", () =>
        {
            using var s = Mem();
            var root = s.Folders.Add(Folder(null, "Oyunlar"));
            ThrowsStore(StoreError.UniqueViolation, () => s.Folders.Add(Folder(null, "OYUNLAR")));
            s.Folders.Add(Folder(root.Id, "Steam"));
            s.Folders.Add(Folder(null, "Steam"));          // same name under a different parent is fine
            ThrowsStore(StoreError.UniqueViolation, () => s.Folders.Add(Folder(root.Id, "steam")));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.Folders.Delete(root.Id));
            Eq(1, s.Folders.Children(root.Id).Count);
            Eq(2, s.Folders.Children(null).Count);
        });

        Add("store: shortcut round trip incl. nulls, unicode and emoji", () =>
        {
            using var s = Mem();
            var f = s.Folders.Add(Folder(null, "Oyunlar"));
            var rec = Sc(@"C:\Users\Çağrı\Desktop\Wrap House Simulator🌯.url", f.Id) with { Kind = ShortcutKind.Url, Target = null, Arguments = null, WorkingDir = null, Url = "steam://rungameid/1", IsShared = true };
            var saved = s.Shortcuts.Add(rec);
            var back = s.Shortcuts.Get(saved.Id)!;
            Eq(saved with { }, back);
            Eq(f.Id, back.FolderId);
            Eq("Wrap House Simulator🌯.url", back.FileName);
            True(back.IsShared && back.Target == null);
            Eq(saved.Id, s.Shortcuts.FindByPathKey(rec.PathKey)!.Id);
            Eq(1, s.Shortcuts.ByFolder(f.Id).Count);
            Eq(1, s.Shortcuts.ByFingerprint("fp1").Count);
        });

        Add("store: shortcut path key unique; folder reference protected", () =>
        {
            using var s = Mem();
            var f = s.Folders.Add(Folder(null, "X"));
            s.Shortcuts.Add(Sc(@"C:\d\a.lnk", f.Id));
            ThrowsStore(StoreError.UniqueViolation, () => s.Shortcuts.Add(Sc(@"c:\D\A.lnk")));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.Folders.Delete(f.Id));
            ThrowsStore(StoreError.ForeignKeyViolation, () => s.Shortcuts.Add(Sc(@"C:\d\b.lnk", 12345)));
        });

        Add("store: update/delete of unknown id reports NotFound", () =>
        {
            using var s = Mem();
            ThrowsStore(StoreError.NotFound, () => s.Publishers.Update(new Publisher(99, "x", Sources.User, null, Now)));
            ThrowsStore(StoreError.NotFound, () => s.Folders.Delete(99));
        });

        Add("store: settings upsert, read, delete", () =>
        {
            using var s = Mem();
            True(s.Settings.Get("k") == null);
            s.Settings.Set("k", "1"); s.Settings.Set("k", "2");
            Eq("2", s.Settings.Get("k"));
            s.Settings.Delete("k");
            True(s.Settings.Get("k") == null);
        });

        Add("store: dates keep full precision", () =>
        {
            using var s = Mem();
            var p = s.Publishers.Add(Pub("A"));
            Eq(Now, s.Publishers.Get(p.Id)!.CreatedUtc);
        });

        Add("store: transaction rolls back everything on failure; nested calls join", () =>
        {
            using var s = Mem();
            Throws<InvalidOperationException>(() => s.InTransaction(() =>
            {
                s.Publishers.Add(Pub("A"));
                s.InTransaction(() => s.Publishers.Add(Pub("B")));
                throw new InvalidOperationException("boom");
            }));
            Eq(0, s.Publishers.List().Count);
            s.InTransaction(() => { s.Publishers.Add(Pub("A")); s.InTransaction(() => s.Publishers.Add(Pub("B"))); });
            Eq(2, s.Publishers.List().Count);
        });

        Add("store: a constraint error inside a transaction rolls back earlier writes", () =>
        {
            using var s = Mem();
            ThrowsStore(StoreError.UniqueViolation, () => s.InTransaction(() => { s.Publishers.Add(Pub("A")); s.Publishers.Add(Pub("a")); }));
            Eq(0, s.Publishers.List().Count);
        });

        Add("store: file database persists across reopen (WAL)", () =>
        {
            var db = Path.Combine(Tmp.Dir(), "sub", "veyraui.db");
            using (var s = SqliteStore.Open(db)) { s.Publishers.Add(Pub("Adobe")); s.Settings.Set("a", "b"); }
            using (var s = SqliteStore.Open(db))
            {
                Eq("Adobe", s.Publishers.List().Single().Name);
                Eq("b", s.Settings.Get("a"));
            }
        });

        Add("store: upgrade runs pending migrations, backs up first, keeps data", () =>
        {
            var dir = Tmp.Dir(); var db = Path.Combine(dir, "d.db"); var bk = Path.Combine(dir, "bk");
            using (var s = SqliteStore.Open(db)) s.Publishers.Add(Pub("Adobe"));
            var next = new List<Migration>(SchemaMigrations.All) { new(Latest + 1, "ALTER TABLE Folder ADD COLUMN Note TEXT;") };
            using (var s = SqliteStore.Open(db, new SqliteStoreOptions { Migrations = next, BackupDirectory = bk }))
            {
                Eq(Latest + 1, s.SchemaVersion);
                Eq("Adobe", s.Publishers.List().Single().Name);
            }
            var backups = Directory.GetFiles(bk, $"veyraui-v{Latest}-*.db");
            Eq(1, backups.Length);
            using (var old = SqliteStore.Open(backups[0])) Eq("Adobe", old.Publishers.List().Single().Name);   // backup is a usable database of the previous version
        });

        Add("store: only the newest N upgrade backups are kept", () =>
        {
            var dir = Tmp.Dir(); var db = Path.Combine(dir, "d.db"); var bk = Path.Combine(dir, "bk");
            var list = new List<Migration>(SchemaMigrations.All);
            using (var s = SqliteStore.Open(db)) { }
            for (var v = Latest + 1; v <= Latest + 4; v++)
            {
                list.Add(new Migration(v, $"CREATE TABLE T{v}(Id INTEGER PRIMARY KEY);"));
                using var s = SqliteStore.Open(db, new SqliteStoreOptions { Migrations = list, BackupDirectory = bk, KeepBackups = 2 });
                Thread.Sleep(15);
            }
            Eq(2, Directory.GetFiles(bk, "veyraui-v*.db").Length);
        });

        Add("store: a failing migration leaves the database untouched", () =>
        {
            var dir = Tmp.Dir(); var db = Path.Combine(dir, "d.db");
            using (var s = SqliteStore.Open(db)) s.Publishers.Add(Pub("Adobe"));
            var bad = new List<Migration>(SchemaMigrations.All) { new(Latest + 1, "CREATE TABLE Ok(Id INTEGER); THIS IS NOT SQL;") };
            ThrowsStore(StoreError.Other, () => SqliteStore.Open(db, new SqliteStoreOptions { Migrations = bad }));
            using var again = SqliteStore.Open(db);
            Eq(Latest, again.SchemaVersion);
            Eq(1, again.Publishers.List().Count);
        });

        Add("store: database from a newer app version is refused, not damaged", () =>
        {
            var db = Path.Combine(Tmp.Dir(), "d.db");
            var future = new List<Migration>(SchemaMigrations.All) { new(Latest + 1, "CREATE TABLE Later(Id INTEGER);") };
            using (var s = SqliteStore.Open(db, new SqliteStoreOptions { Migrations = future })) { }
            ThrowsStore(StoreError.DatabaseNewerThanApp, () => SqliteStore.Open(db));
            using var ok = SqliteStore.Open(db, new SqliteStoreOptions { Migrations = future });
            Eq(Latest + 1, ok.SchemaVersion);
        });

        Add("store: a file that is not a database is reported as Corrupt", () =>
        {
            var db = Path.Combine(Tmp.Dir(), "d.db");
            File.WriteAllBytes(db, System.Text.Encoding.UTF8.GetBytes(new string('x', 4096)));
            ThrowsStore(StoreError.Corrupt, () => SqliteStore.Open(db));
        });
    }
}
