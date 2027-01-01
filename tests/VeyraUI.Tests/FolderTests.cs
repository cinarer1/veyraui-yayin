using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Text;
using VeyraUI.Storage.Sqlite;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class FolderTests
{
    private static (SqliteStore Store, FolderService Svc) New()
    {
        var s = SqliteStore.OpenInMemory();
        return (s, new FolderService(s));
    }

    public static void Register()
    {
        Add("names: first-letter-only casing with Turkish rules", () =>
        {
            Eq("Oyunlar", Names.SentenceCase("OYUNLAR", true));
            Eq("İş", Names.SentenceCase("iş", true));
            Eq("Işık", Names.SentenceCase("IŞIK", true));
            Eq("Diğer oyunlar", Names.SentenceCase("DİĞER OYUNLAR", true));
            Eq("Video ve fotoğraf", Names.SentenceCase("  video   ve fotoğraf ", true));
            Eq("Island", Names.SentenceCase("ISLAND", false));
            Eq("", Names.SentenceCase("   ", true));
        });

        Add("names: identity key follows NTFS-style folding (i = ı = I, İ separate)", () =>
        {
            Eq(Names.Key("kız"), Names.Key("KIZ"));
            Eq(Names.Key("kız"), Names.Key("kiz"));
            Eq(Names.Key(" Steam  "), Names.Key("steam"));
            True(Names.Key("İş") != Names.Key("iş"), "dotted capital İ stays distinct");
        });

        Add("naming: valid and invalid Windows folder names", () =>
        {
            foreach (var ok in new[] { "Oyunlar", "Battle.net", "Diğer oyunlar", "EA App", "a", "Video ve fotoğraf" })
                True(FolderNaming.Problem(ok) == null, ok);
            foreach (var bad in new[] { "", "  ", "a/b", "a\\b", "a:b", "a*b", "a?b", "a<b", "a|b", "a\"b", "end.", "CON", "con.txt", "Nul", "COM1", "LPT9", new string('x', 81), "tab\there" })
                True(FolderNaming.Problem(bad) != null, "should be invalid: " + bad);
        });

        Add("folders: create root and nested folders with sort order", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "Oyunlar"); var b = f.Create(null, "Programlar");
            var st = f.Create(a.Id, "Steam");
            Eq(0, a.SortOrder); Eq(1, b.SortOrder); Eq(a.Id, st.ParentId);
            Eq("Oyunlar/Steam", string.Join("/", f.GetSegments(st.Id)));
        });

        Add("folders: duplicate sibling names rejected case-insensitively, same name elsewhere is fine", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "Oyunlar"); var b = f.Create(null, "Programlar");
            ThrowsVeyraUI(VeyraUIError.DuplicateName, () => f.Create(null, "OYUNLAR"));
            ThrowsVeyraUI(VeyraUIError.DuplicateName, () => f.Create(null, "  oyunlar "));
            f.Create(a.Id, "Diğer"); f.Create(b.Id, "Diğer");
        });

        Add("folders: invalid names and unknown parents are rejected", () =>
        {
            var (s, f) = New(); using var _ = s;
            ThrowsVeyraUI(VeyraUIError.InvalidName, () => f.Create(null, "a/b"));
            ThrowsVeyraUI(VeyraUIError.FolderNotFound, () => f.Create(999, "X"));
        });

        Add("folders: rename (case-only change allowed, clash rejected)", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "oyunlar"); f.Create(null, "Programlar");
            Eq("Oyunlar", f.Rename(a.Id, "Oyunlar").Name);
            ThrowsVeyraUI(VeyraUIError.DuplicateName, () => f.Rename(a.Id, "PROGRAMLAR"));
            ThrowsVeyraUI(VeyraUIError.InvalidName, () => f.Rename(a.Id, "bad|name"));
        });

        Add("folders: move works, cycles and self-moves are blocked", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "A"); var b = f.Create(a.Id, "B"); var c = f.Create(b.Id, "C"); var d = f.Create(null, "D");
            ThrowsVeyraUI(VeyraUIError.CycleDetected, () => f.Move(a.Id, a.Id));
            ThrowsVeyraUI(VeyraUIError.CycleDetected, () => f.Move(a.Id, c.Id));
            Eq(d.Id, f.Move(a.Id, d.Id).ParentId);
            Eq("D/A/B/C", string.Join("/", f.GetSegments(c.Id)));
            Eq(null, f.Move(c.Id, null).ParentId);
        });

        Add("folders: move into a parent that already has that name is rejected", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "A"); var x1 = f.Create(null, "Steam"); var x2 = f.Create(a.Id, "Steam");
            ThrowsVeyraUI(VeyraUIError.DuplicateName, () => f.Move(x2.Id, null));
        });

        Add("folders: nesting depth is limited (also when moving subtrees)", () =>
        {
            var (s, f) = New(); using var _ = s;
            long? parent = null;
            for (var i = 0; i < FolderService.MaxDepth; i++) parent = f.Create(parent, "L" + i).Id;
            ThrowsVeyraUI(VeyraUIError.TooDeep, () => f.Create(parent, "Too deep"));
            var other = f.Create(null, "Other"); var kid = f.Create(other.Id, "Kid");
            ThrowsVeyraUI(VeyraUIError.TooDeep, () => f.Move(other.Id, parent));
        });

        Add("folders: only empty folders can be deleted", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "A"); var b = f.Create(a.Id, "B");
            ThrowsVeyraUI(VeyraUIError.FolderNotEmpty, () => f.Delete(a.Id));
            s.Shortcuts.Add(new ShortcutRecord(0, "k", "C:\\k.lnk", "k.lnk", ShortcutKind.Lnk, "UserDesktop", false, "fp", null, null, null, null, 0, null, null, b.Id, ShortcutStatus.Present, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
            ThrowsVeyraUI(VeyraUIError.FolderNotEmpty, () => f.Delete(b.Id));
            s.Shortcuts.Delete(s.Shortcuts.List().Single().Id);
            f.Delete(b.Id); f.Delete(a.Id);
            ThrowsVeyraUI(VeyraUIError.FolderNotFound, () => f.Delete(a.Id));
        });

        Add("folders: reorder must list exactly the siblings", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "A"); var b = f.Create(null, "B"); var c = f.Create(null, "C");
            f.Reorder(null, [c.Id, a.Id, b.Id]);
            Eq("C,A,B", string.Join(",", f.GetTree().Select(n => n.Node.Name)));
            ThrowsVeyraUI(VeyraUIError.ReorderMismatch, () => f.Reorder(null, [a.Id, b.Id]));
            ThrowsVeyraUI(VeyraUIError.ReorderMismatch, () => f.Reorder(null, [a.Id, a.Id, b.Id]));
            ThrowsVeyraUI(VeyraUIError.ReorderMismatch, () => f.Reorder(null, [a.Id, b.Id, 999]));
        });

        Add("folders: full path resolves under the desktop and rejects overly long paths", () =>
        {
            var (s, f) = New(); using var _ = s;
            var a = f.Create(null, "Oyunlar"); var b = f.Create(a.Id, "Steam");
            Eq(Path.Combine("/desk", "Oyunlar", "Steam"), f.GetFullPath("/desk", b.Id));
            long? p = null;
            for (var i = 0; i < 4; i++) p = f.Create(p, new string((char)('a' + i), 60)).Id;
            ThrowsVeyraUI(VeyraUIError.PathTooLong, () => f.GetFullPath("/desk", p!.Value));
        });

        Add("template: Turkish default creates the agreed structure with correct naming", () =>
        {
            var (s, f) = New(); using var _ = s;
            var t = FolderTemplates.Default(true);
            Eq(t.NodeCount, f.PreviewTemplate(t).Count); Eq(28, t.NodeCount);
            True(f.PreviewTemplate(t).All(x => !x.Exists), "nothing exists yet");
            var r = f.ApplyTemplate(t);
            Eq(t.NodeCount, r.Created); Eq(0, r.AlreadyExisting);
            Eq(3, f.GetTree().Count);
            var brands = new HashSet<string> { "Steam", "Epic Games", "Ubisoft Connect", "EA App", "Riot Games", "Xbox", "Battle.net", "GOG Galaxy", "Adobe", "Microsoft", "Google" };
            foreach (var n in s.Folders.List().Where(x => !brands.Contains(x.Name)))
                Eq(Names.SentenceCase(n.Name, true), n.Name, "generic folder name casing");
            True(s.Folders.List().Any(x => x.Name == "Diğer oyunlar") && s.Folders.List().Any(x => x.Name == "Yardımcı araçlar"));
        });

        Add("template: applying twice (or onto existing folders) merges instead of failing", () =>
        {
            var (s, f) = New(); using var _ = s;
            f.Create(null, "OYUNLAR");     // pre-existing, different casing
            var r = f.ApplyTemplate(FolderTemplates.Default(true));
            var n = FolderTemplates.Default(true).NodeCount;
            Eq(n - 1, r.Created); Eq(1, r.AlreadyExisting);
            var r2 = f.ApplyTemplate(FolderTemplates.Default(true));
            Eq(0, r2.Created); Eq(n, r2.AlreadyExisting);
            Eq(n, s.Folders.List().Count);
        });

        Add("template: empty template and English template", () =>
        {
            var (s, f) = New(); using var _ = s;
            Eq(0, f.ApplyTemplate(FolderTemplates.Empty).Created);
            Eq(FolderTemplates.Default(false).NodeCount, f.ApplyTemplate(FolderTemplates.Default(false)).Created);
            True(s.Folders.List().Any(x => x.Name == "Other games"));
            foreach (var name in new[] { "Ofis", "İletişim", "Medya", "Donanım", "Güvenlik", "Web uygulamaları" })
                True(FolderTemplates.Default(true).Roots.SelectMany(r => r.Children).Any(c => c.Name == name), "Turkish template has folder " + name);
        });
    }
}
