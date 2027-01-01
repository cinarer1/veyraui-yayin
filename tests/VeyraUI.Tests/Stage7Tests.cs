using System.IO.Compression;
using VeyraUI.Core;
using VeyraUI.Core.Editing;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Transfer;
using VeyraUI.Presentation.Demo;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage7Tests
{
    private static readonly byte[] Png = TestIcon.RenderPng(64, (200, 0, 0), (0, 0, 200));

    private static DemoEnvironment Env()
    {
        var env = DemoEnvironment.Create("en");
        env.Backend.Refresh();
        return env;
    }

    /// <summary>A PC with a folder that has a logo, an own record, a taught rule and a launcher link.</summary>
    private static byte[] Sample()
    {
        using var env = Env();
        var b = env.Backend;
        var folder = b.EnsureFolder("Mine/Tools");
        b.SetFolderLogo(folder, Png, "logo.png");
        b.Entities.Add(EntityType.Publisher, "Acme");
        var item = b.Refresh().Results.First(r => r.Shortcut.FileName == "My Tool.lnk");
        b.Teach(item.Facts, new TeachInput("Tool", null, null, null, null, folder, TeachScope.ThisShortcut));
        b.BindLaunchers("Games/Launchers");
        b.SaveSettings(b.LoadSettings() with { ScanIntervalMinutes = 90, StartWithWindows = true, BackgroundWatch = true });
        return b.ExportSettings();
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            foreach (var (name, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
        return buffer.ToArray();
    }

    private static void Rejected(byte[] bytes)
    {
        try { SettingsArchive.Read(bytes); }
        catch (VeyraUIException e) { Eq(VeyraUIError.InvalidArchive, e.Code); return; }
        throw new Exception("accepted");
    }

    private static void Temp(Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("veyraui-recover-").FullName;
        try { body(dir); } finally { Directory.Delete(dir, true); }
    }

    public static void Register()
    {
        Add("archive: previous settings format remains readable", () =>
        {
            var json = """{"format":"${format}","version":1,"settings":{},"folders":[],"entities":[],"rules":[],"bindings":[]}""".Replace("${format}", LegacyCompatibility.SettingsFormat);
            var content = SettingsArchive.Read(Zip((LegacyCompatibility.SettingsManifest, json)));
            Eq(SettingsArchive.Format, content.Data.Format);
        });
        Add("archive: a second PC gets folders, logo, records, rules and links; import is repeatable", () =>
        {
            var zip = Sample();
            using var env = Env();
            var b = env.Backend;
            var files = string.Join(",", Directory.GetFiles(env.Desktop, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            var content = SettingsArchive.Read(zip);
            var first = b.ImportSettings(content);
            True(first.Folders >= 2 && first.Rules == 1 && first.Logos >= 1, first.ToString());
            True(b.Folders.FindByPath(["Mine", "Tools"])!.IconAssetId != null, "folder logo");
            True(b.Entities.List(EntityType.Publisher).Any(p => p.Name == "Acme"));
            var s = b.LoadSettings();
            Eq(90, s.ScanIntervalMinutes);
            True(!s.StartWithWindows && !s.BackgroundWatch, "machine settings stay");
            var second = b.ImportSettings(content);
            Eq(0, second.Folders + second.Rules + second.Bindings + second.Entities);
            Eq(files, string.Join(",", Directory.GetFiles(env.Desktop, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)));
        });

        Add("archive: an invalid folder name imports nothing at all", () =>
        {
            using var env = Env();
            var json = """{"format":"veyraui-settings","version":1,"settings":{},"folders":[{"path":["Good"]},{"path":["..","x"]}],"entities":[],"rules":[],"bindings":[]}""";
            try { env.Backend.ImportSettings(SettingsArchive.Read(Zip(("veyraui.json", json)))); throw new Exception("accepted"); }
            catch (VeyraUIException e) { Eq(VeyraUIError.InvalidName, e.Code); }
            Eq(0, env.Backend.GetFolderTree().Count);
        });

        Add("archive: foreign, damaged and oversized files are refused", () =>
        {
            Rejected([1, 2, 3]);
            Rejected(Zip(("readme.txt", "x")));
            Rejected(Zip(("veyraui.json", "{}")));
            // valid in every way except its size
            const string valid = """{"format":"veyraui-settings","version":1,"settings":{},"folders":[],"entities":[],"rules":[],"bindings":[]}""";
            SettingsArchive.Read(Zip(("veyraui.json", valid)));
            Rejected(Zip(("veyraui.json", valid + new string(' ', SettingsArchive.MaxManifestBytes))));
            Rejected(Zip(("veyraui.json", """{"format":"veyraui-settings","version":2,"settings":{},"folders":[],"entities":[],"rules":[],"bindings":[]}""")));
        });

        Add("recovery: the damaged database is kept and the newest good backup returns", () => Temp(dir =>
        {
            var db = Path.Combine(dir, "d.db");
            var backups = Path.Combine(dir, "bk");
            Directory.CreateDirectory(backups);
            using (var store = SqliteStore.Open(db)) store.Publishers.Add(new Core.Model.Publisher(0, "Kept", "user", null, DateTimeOffset.UtcNow));
            var good = Path.Combine(backups, "veyraui-daily-20260101.db");
            File.Copy(db, good);
            File.SetLastWriteTimeUtc(good, DateTime.UtcNow.AddDays(-2));
            File.WriteAllText(Path.Combine(backups, "veyraui-daily-20260102.db"), "newer but broken");
            File.WriteAllText(db, "garbage, not a database, long enough to be read as a header ..........................");
            try { SqliteStore.Open(db).Dispose(); throw new Exception("opened garbage"); }
            catch (StoreException e) { Eq(StoreError.Corrupt, e.Kind); }

            var r = DatabaseRecovery.Recover(db, backups, DateTimeOffset.UtcNow);
            Eq(good, r.RestoredFrom);
            True(File.ReadAllText(r.KeptAs).StartsWith("garbage"), "damaged file kept");
            using var back = SqliteStore.Open(db);
            Eq("Kept", back.Publishers.List().Single().Name);
        }));

        Add("recovery: without a usable backup an empty database starts", () => Temp(dir =>
        {
            var db = Path.Combine(dir, "d.db");
            File.WriteAllText(db, "garbage garbage garbage garbage garbage garbage garbage garbage garbage garbage garbage");
            var r = DatabaseRecovery.Recover(db, Path.Combine(dir, "none"), DateTimeOffset.UtcNow);
            True(r.RestoredFrom == null && File.Exists(r.KeptAs));
            using var store = SqliteStore.Open(db);
            Eq(0, store.Publishers.List().Count);
        }));

        Add("store: a daily backup is made once per day and old ones are pruned", () => Temp(dir =>
        {
            using var store = SqliteStore.Open(Path.Combine(dir, "d.db"));
            var backups = Path.Combine(dir, "bk");
            var day = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            for (var i = 0; i < 4; i++) { store.BackupDaily(backups, day.AddDays(i), keep: 2); store.BackupDaily(backups, day.AddDays(i), keep: 2); }
            Eq("veyraui-daily-20260103.db,veyraui-daily-20260104.db", string.Join(",", Directory.GetFiles(backups).Select(Path.GetFileName).Order()));
        }));
    }
}
