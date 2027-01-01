using VeyraUI.Core;
using VeyraUI.Core.Model;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

/// <summary>Test double: a ".lnk" file contains "target|args|workdir|icon"; "CORRUPT" makes the read fail.</summary>
public sealed class FakeReader : IShortcutReader
{
    public ShortcutData ReadLnk(string path)
    {
        var parts = File.ReadAllText(path).Split('|');
        if (parts[0] == "CORRUPT") throw new InvalidDataException("not a valid shortcut");
        string? N(int i) => i < parts.Length && parts[i].Length > 0 ? parts[i] : null;
        return new ShortcutData(N(0), N(1), N(2), N(3), 0, null, true);
    }
}

public static class ShortcutTests
{
    public static string Mk(string dir, string name, string content)
    {
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, content);
        return p;
    }

    private static ScanResult Scan(string dir, bool recursive = false, Func<string, bool>? exists = null)
        => new ShortcutScanner(new FakeReader(), exists ?? (_ => true)).Scan([new ScanLocation(ShortcutLocations.UserDesktop, dir, Recursive: recursive)]);

    public static void Register()
    {
        Add("fingerprint: same target+args match across case/slashes/spacing; different args differ", () =>
        {
            string F(string t, string a) => ShortcutFingerprint.Compute(ShortcutKind.Lnk, t, a, null, "x.lnk", null);
            Eq(F(@"C:\Chrome\chrome.exe", "--a  --b"), F(@"c:/chrome/CHROME.exe", "--A --b"));
            True(F(@"C:\Chrome\chrome.exe", "") != F(@"C:\Chrome\chrome.exe", "--incognito"));
            True(F(@"C:\a.exe", "") != F(@"C:\b.exe", ""));
            Eq(ShortcutFingerprint.Compute(ShortcutKind.Url, null, null, "STEAM://rungameid/1 ", "a.url", null), ShortcutFingerprint.Compute(ShortcutKind.Url, null, null, "steam://rungameid/1", "b.url", null));
        });

        Add("fingerprint: shortcuts without a target (packaged apps) do not all collapse into one", () =>
        {
            string F(string n) => ShortcutFingerprint.Compute(ShortcutKind.Lnk, null, null, null, n, null);
            True(F("Calculator.lnk") != F("Photos.lnk"));
        });

        Add("scanner: reads lnk and url files and ignores everything else", () =>
        {
            var d = Tmp.Dir();
            Mk(d, "Game.lnk", @"C:\Games\g.exe|-windowed|C:\Games|C:\Games\g.ico");
            Mk(d, "Steam Game.url", "[InternetShortcut]\r\nURL=steam://rungameid/730\r\nIconFile=C:\\i.ico\r\nIconIndex=1\r\n");
            Mk(d, "notes.txt", "x"); Mk(d, "desktop.ini", "x");
            var r = Scan(d);
            Eq(2, r.Items.Count); Eq(0, r.Problems.Count);
            var lnk = r.Items.Single(i => i.Kind == ShortcutKind.Lnk);
            Eq(@"C:\Games\g.exe", lnk.Target); Eq("-windowed", lnk.Arguments); Eq(@"C:\Games", lnk.WorkingDir); Eq(@"C:\Games\g.ico", lnk.IconPath);
            var url = r.Items.Single(i => i.Kind == ShortcutKind.Url);
            Eq("steam://rungameid/730", url.Url); Eq(1, url.IconIndex);
        });

        Add("scanner: marks broken targets and target-less shortcuts", () =>
        {
            var d = Tmp.Dir();
            Mk(d, "Ok.lnk", @"C:\ok.exe"); Mk(d, "Broken.lnk", @"C:\gone.exe"); Mk(d, "Packaged.lnk", "");
            var r = Scan(d, exists: p => p == @"C:\ok.exe");
            True(!r.Items.Single(i => i.FileName == "Ok.lnk").TargetMissing);
            True(r.Items.Single(i => i.FileName == "Broken.lnk").TargetMissing);
            var pk = r.Items.Single(i => i.FileName == "Packaged.lnk");
            True(pk.NoTarget && !pk.TargetMissing);
        });

        Add("scanner: one unreadable file becomes a problem, the rest is still scanned", () =>
        {
            var d = Tmp.Dir();
            Mk(d, "Good.lnk", @"C:\a.exe"); var bad = Mk(d, "Bad.lnk", "CORRUPT");
            var r = Scan(d);
            Eq(1, r.Items.Count); Eq(1, r.Problems.Count); Eq(bad, r.Problems[0].Path);
        });

        Add("scanner: missing location is reported, not thrown", () =>
        {
            var r = Scan(Path.Combine(Tmp.Dir(), "nope"));
            Eq(0, r.Items.Count); Eq(1, r.UnavailableLocations.Count); Eq(0, r.ScannedLocations.Count);
        });

        Add("scanner: recursion is opt-in and hidden folders are skipped", () =>
        {
            var d = Tmp.Dir();
            Mk(d, "Top.lnk", @"C:\t.exe"); Mk(Path.Combine(d, "Sub"), "Deep.lnk", @"C:\d.exe"); Mk(Path.Combine(d, ".hidden"), "Secret.lnk", @"C:\s.exe");
            var hiddenDir = Path.Combine(d, ".hidden");
            File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);   // explicit: on Windows a leading dot does not hide a folder
            Eq(1, Scan(d).Items.Count);
            Eq(2, Scan(d, recursive: true).Items.Count);
        });

        // ---------- sync ----------
        Add("sync: first scan adds, second scan changes nothing", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); Mk(d, "A.lnk", @"C:\a.exe"); Mk(d, "B.lnk", @"C:\b.exe");
            var sync = new ShortcutSync(s);
            var r1 = sync.Apply(Scan(d)); Eq(2, r1.Added);
            var r2 = sync.Apply(Scan(d)); Eq(0, r2.Added); Eq(2, r2.Unchanged); Eq(0, r2.Updated);
            Eq(2, s.Shortcuts.List().Count);
        });

        Add("sync: changed arguments update the record and keep user assignments", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); var p = Mk(d, "A.lnk", @"C:\a.exe|-x");
            var sync = new ShortcutSync(s); sync.Apply(Scan(d));
            var f = s.Folders.Add(new FolderNode(0, null, "F", 0, null, DateTimeOffset.UtcNow));
            var rec = s.Shortcuts.List().Single(); s.Shortcuts.Update(rec with { FolderId = f.Id });
            File.WriteAllText(p, @"C:\a.exe|-y");
            var r = sync.Apply(Scan(d)); Eq(1, r.Updated);
            var after = s.Shortcuts.List().Single();
            Eq("-y", after.Arguments); Eq(f.Id, after.FolderId);
            True(after.Fingerprint != rec.Fingerprint);
        });

        Add("sync: deleted file is marked Missing and revives when it returns", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); var p = Mk(d, "A.lnk", @"C:\a.exe");
            var sync = new ShortcutSync(s); sync.Apply(Scan(d));
            File.Delete(p);
            Eq(1, sync.Apply(Scan(d)).MarkedMissing);
            Eq(ShortcutStatus.Missing, s.Shortcuts.List().Single().Status);
            Eq(0, sync.Apply(Scan(d)).MarkedMissing);                      // not counted again
            File.WriteAllText(p, @"C:\a.exe");
            Eq(1, sync.Apply(Scan(d)).Reappeared);
            Eq(ShortcutStatus.Present, s.Shortcuts.List().Single().Status);
        });

        Add("sync: a shortcut moved by hand is recognised (same fingerprint) and keeps its assignment", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); var p = Mk(d, "A.lnk", @"C:\a.exe|-x");
            var sync = new ShortcutSync(s); sync.Apply(Scan(d, true));
            var app = s.Apps.Add(new AppEntry(0, "A", null, null, null, Sources.User, null, DateTimeOffset.UtcNow));
            var rec = s.Shortcuts.List().Single(); s.Shortcuts.Update(rec with { AppId = app.Id });
            var moved = Path.Combine(d, "Sub", "A renamed.lnk"); Directory.CreateDirectory(Path.GetDirectoryName(moved)!); File.Move(p, moved);
            var r = sync.Apply(Scan(d, true));
            Eq(1, r.Relocated); Eq(0, r.Added); Eq(0, r.MarkedMissing);
            var after = s.Shortcuts.List().Single();
            Eq(rec.Id, after.Id); Eq(moved, after.Path); Eq(app.Id, after.AppId);
        });

        Add("sync: ambiguous look-alikes are not merged (no guessing)", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); var a = Mk(d, "A.lnk", @"C:\a.exe"); var b = Mk(d, "B.lnk", @"C:\a.exe");
            var sync = new ShortcutSync(s); sync.Apply(Scan(d, true));
            File.Delete(a); File.Delete(b);
            Mk(Path.Combine(d, "X"), "C.lnk", @"C:\a.exe");
            var r = sync.Apply(Scan(d, true));
            Eq(0, r.Relocated); Eq(1, r.Added); Eq(2, r.MarkedMissing);
        });

        Add("sync: unreadable files and unscanned locations are never marked missing", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); var p = Mk(d, "A.lnk", @"C:\a.exe");
            var other = Tmp.Dir(); Mk(other, "Pub.lnk", @"C:\p.exe");
            var sync = new ShortcutSync(s);
            var both = new[] { new ScanLocation(ShortcutLocations.UserDesktop, d), new ScanLocation(ShortcutLocations.PublicDesktop, other, IsShared: true) };
            sync.Apply(new ShortcutScanner(new FakeReader(), _ => true).Scan(both));
            File.WriteAllText(p, "CORRUPT");                       // unreadable now
            Directory.Delete(other, true);                         // location vanished entirely
            var r = sync.Apply(new ShortcutScanner(new FakeReader(), _ => true).Scan(both));
            Eq(0, r.MarkedMissing);
            True(s.Shortcuts.List().All(x => x.Status == ShortcutStatus.Present));
        });

        Add("sync: shared (Public Desktop) flag is stored", () =>
        {
            using var s = SqliteStore.OpenInMemory();
            var d = Tmp.Dir(); Mk(d, "P.lnk", @"C:\p.exe");
            new ShortcutSync(s).Apply(new ShortcutScanner(new FakeReader(), _ => true).Scan([new ScanLocation(ShortcutLocations.PublicDesktop, d, IsShared: true)]));
            True(s.Shortcuts.List().Single().IsShared);
        });
    }
}
