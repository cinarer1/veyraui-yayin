using System.Security.Cryptography;
using System.Text;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Planning;

public sealed record PlanOptions(ConfidenceLevel MinLevel = ConfidenceLevel.High, bool AcceptNewSubfolders = true, string Language = "tr");

public enum SkipReason { Unknown, LowConfidence, NeedsChoice, Shared, Missing, AlreadyPlaced, Conflict, PathTooLong, NotTracked }

public sealed record PlanMove(
    long ShortcutId, string FileName, string FromPath, long? FolderId, long? NewSubfolderParentId, string? NewSubfolderName,
    IReadOnlyList<string> DestPath, string Label, ConfidenceLevel Level, double Score, string Reason);

public sealed record PlanSkip(string FileName, SkipReason Reason, string Detail);
public sealed record PlanGroup(string Label, IReadOnlyList<string> DestPath, int Count, IReadOnlyList<string> Files);

/// <summary>What WOULD happen. Nothing is changed until the user confirms this exact plan (identified by <see cref="PlanId"/>).</summary>
public sealed record OrganizationPlan(
    string PlanId, IReadOnlyList<PlanMove> Moves, IReadOnlyList<PlanSkip> Skipped,
    IReadOnlyList<PlanGroup> Groups, IReadOnlyList<IReadOnlyList<string>> FoldersToCreate);

public static class PlanBuilder
{
    public static OrganizationPlan Build(IStore store, string desktopRoot, IReadOnlyList<ClassifiedShortcut> items, PlacementPlanner planner, PlanOptions o)
    {
        var moves = new List<PlanMove>(); var skips = new List<PlanSkip>();
        foreach (var c in items.OrderBy(i => i.Shortcut.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var name = c.Shortcut.FileName;
            var rec = store.Shortcuts.FindByPathKey(PathUtil.Key(c.Shortcut.Path));
            if (rec == null) { skips.Add(new(name, SkipReason.NotTracked, "not in the database yet; scan first")); continue; }
            if (rec.IsShared) { skips.Add(new(name, SkipReason.Shared, "Public Desktop: moving it needs administrator permission (not supported yet)")); continue; }
            if (rec.Status != ShortcutStatus.Present) { skips.Add(new(name, SkipReason.Missing, "file no longer exists")); continue; }

            var r = c.Result;
            if (r.IsUnknown) { skips.Add(new(name, SkipReason.Unknown, "not recognised with enough confidence")); continue; }
            if ((int)r.Level > (int)o.MinLevel) { skips.Add(new(name, SkipReason.LowConfidence, $"confidence {r.Score:0.00} is below the chosen level")); continue; }

            var s = planner.Suggest(r, name);
            if (s.NeedsUserChoice || s.FolderPath == null) { skips.Add(new(name, SkipReason.NeedsChoice, s.Reason)); continue; }

            var dest = s.FolderPath; var folderId = s.FolderId; long? subParent = null; string? subName = null;
            if (s.NewSubfolderName != null && o.AcceptNewSubfolders) { dest = [.. s.FolderPath, s.NewSubfolderName]; folderId = null; subParent = s.NewSubfolderParentId; subName = s.NewSubfolderName; }

            string destDir;
            try { destDir = FolderPaths.FullPath(desktopRoot, dest); }
            catch (VeyraUIException) { skips.Add(new(name, SkipReason.PathTooLong, "destination path is too long")); continue; }

            if (string.Equals(Path.GetDirectoryName(rec.Path), destDir, StringComparison.OrdinalIgnoreCase)) { skips.Add(new(name, SkipReason.AlreadyPlaced, "already in the right folder")); continue; }
            if (File.Exists(Path.Combine(destDir, rec.FileName))) { skips.Add(new(name, SkipReason.Conflict, "a file with this name already exists in the destination")); continue; }

            moves.Add(new PlanMove(rec.Id, name, rec.Path, folderId, subParent, subName, dest, Label(r, subName != null || IsDemoFolder(dest), o.Language), r.Level, r.Score, s.Reason));
        }

        return Assemble(desktopRoot, moves, skips);
    }

    /// <summary>Builds groups, the list of folders to create and the plan id from a set of moves (also used for user-selected subsets).</summary>
    public static OrganizationPlan Assemble(string desktopRoot, IReadOnlyList<PlanMove> moves, IReadOnlyList<PlanSkip> skips)
    {
        var groups = moves.GroupBy(m => (m.Label, Path: string.Join("/", m.DestPath)))
            .Select(g => new PlanGroup(g.Key.Label, g.First().DestPath, g.Count(), g.Select(m => m.FileName).ToList())).OrderByDescending(g => g.Count).ThenBy(g => g.Label).ToList();

        var folders = new List<IReadOnlyList<string>>();
        foreach (var m in moves)
            for (var depth = 1; depth <= m.DestPath.Count; depth++)
            {
                var seg = m.DestPath.Take(depth).ToList();
                if (Directory.Exists(Path.Combine([desktopRoot, .. seg])) || folders.Any(f => f.SequenceEqual(seg, StringComparer.OrdinalIgnoreCase))) continue;
                folders.Add(seg);
            }
        folders = folders.OrderBy(f => f.Count).ThenBy(f => string.Join("/", f), StringComparer.OrdinalIgnoreCase).ToList();

        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", moves.Select(m => $"{m.ShortcutId}|{string.Join("/", m.DestPath)}|{m.FileName}").OrderBy(x => x, StringComparer.Ordinal)))))[..12].ToLowerInvariant();
        return new OrganizationPlan(id, moves, skips, groups, folders);
    }

    /// <summary>A new plan that contains only the moves the user kept selected. Its id differs, so it must be confirmed as shown.</summary>
    public static OrganizationPlan Subset(OrganizationPlan plan, string desktopRoot, Func<PlanMove, bool> keep) => Assemble(desktopRoot, plan.Moves.Where(keep).ToList(), plan.Skipped);

    private static bool IsDemoFolder(IReadOnlyList<string> p) => p.Count > 0 && p[^1] is "Demolar" or "Demos";

    private static string Label(Classification r, bool demo, string lang)
    {
        var tr = lang == "tr";
        switch (r.Kind)
        {
            case EntryKind.Game:
                var plat = r.PlatformName ?? (tr ? "" : "");
                return demo ? (tr ? $"{plat} demosu".Trim() : $"{plat} demo".Trim()) : (tr ? $"{plat} oyunu".Trim() : $"{plat} game".Trim());
            case EntryKind.WebApp: return tr ? "web uygulaması" : "web app";
            case EntryKind.Launcher: return tr ? "başlatıcı" : "launcher";
            default:
                return tr ? "program" : "program";   // programs are grouped by destination folder; the folder name already says who they belong to
        }
    }
}

public static class PlanFormatter
{
    public static IReadOnlyList<string> Format(OrganizationPlan p, string lang)
    {
        var tr = lang == "tr"; var lines = new List<string>();
        lines.Add(tr ? $"Plan {p.PlanId}: {p.Moves.Count} kısayol taşınacak" : $"Plan {p.PlanId}: {p.Moves.Count} shortcuts will be moved");
        foreach (var g in p.Groups) lines.Add($"  {g.Count} {g.Label}  →  {string.Join("/", g.DestPath)}");
        if (p.FoldersToCreate.Count > 0)
            lines.Add((tr ? "Masaüstünde oluşturulacak klasörler: " : "Folders that will be created on the desktop: ") + string.Join(", ", p.FoldersToCreate.Select(f => string.Join("/", f))));
        if (p.Skipped.Count > 0)
        {
            lines.Add(tr ? "Dokunulmayacaklar:" : "Left untouched:");
            foreach (var g in p.Skipped.GroupBy(s => s.Reason).OrderBy(g => g.Key))
                lines.Add($"  {g.Count()} × {Reason(g.Key, tr)}  ({string.Join(", ", g.Select(s => s.FileName).Take(4))}{(g.Count() > 4 ? ", …" : "")})");
        }
        return lines;
    }

    /// <summary>The sentence a background notification shows: "8 Steam oyunu tespit edildi. Bunları Oyunlar/Steam klasörüne taşımak ister misin?"</summary>
    public static string Question(PlanGroup g, string lang) => lang == "tr"
        ? $"{g.Count} {g.Label} tespit edildi. Bunları {string.Join("/", g.DestPath)} klasörüne taşımak ister misin?"
        : $"{g.Count} {g.Label} found. Move them to {string.Join("/", g.DestPath)}?";

    private static string Reason(SkipReason r, bool tr) => (r, tr) switch
    {
        (SkipReason.Unknown, true) => "bilinmeyen (kendiliğinden hiçbir yere konmaz)", (SkipReason.Unknown, false) => "unknown (never placed automatically)",
        (SkipReason.LowConfidence, true) => "orta güvenli (isteğe bağlı: --min-level medium)", (SkipReason.LowConfidence, false) => "medium confidence (optional: --min-level medium)",
        (SkipReason.NeedsChoice, true) => "nereye gideceğini sen seçmelisin", (SkipReason.NeedsChoice, false) => "you need to choose the destination",
        (SkipReason.Shared, true) => "ortak masaüstü (yönetici izni gerekir)", (SkipReason.Shared, false) => "shared desktop (needs administrator permission)",
        (SkipReason.Missing, true) => "dosyası yok", (SkipReason.Missing, false) => "file missing",
        (SkipReason.AlreadyPlaced, true) => "zaten doğru klasörde", (SkipReason.AlreadyPlaced, false) => "already in place",
        (SkipReason.Conflict, true) => "hedefte aynı adlı dosya var", (SkipReason.Conflict, false) => "name clash at destination",
        (SkipReason.PathTooLong, true) => "yol çok uzun", (SkipReason.PathTooLong, false) => "path too long",
        (_, true) => "veritabanında yok (önce tara)", _ => "not scanned yet",
    };
}

public sealed record PlanResult(Shortcuts.MoveOutcome Outcome, int SubfoldersCreated, IReadOnlyList<string> Messages);

public sealed class PlanExecutor(IStore store, Shortcuts.ShortcutMover mover)
{
    public PlanResult Execute(OrganizationPlan plan, string description)
    {
        var folders = new FolderService(store);
        var createdIds = new List<long>(); var subIds = new Dictionary<(long Parent, string Key), long>();
        var messages = new List<string>();

        foreach (var (parent, name) in plan.Moves.Where(m => m.NewSubfolderName != null).Select(m => (m.NewSubfolderParentId!.Value, m.NewSubfolderName!)).Distinct())
        {
            var key = Text.Names.Key(name);
            var existing = store.Folders.Children(parent).FirstOrDefault(f => Text.Names.Key(f.Name) == key);
            if (existing != null) { subIds[(parent, key)] = existing.Id; continue; }
            var made = folders.Create(parent, name); createdIds.Add(made.Id); subIds[(parent, key)] = made.Id;
        }

        var requests = plan.Moves.Select(m => new Shortcuts.MoveRequest(m.ShortcutId, m.FolderId ?? subIds[(m.NewSubfolderParentId!.Value, Text.Names.Key(m.NewSubfolderName!))])).ToList();
        var outcome = mover.Move(requests, description);

        foreach (var id in createdIds)    // a subfolder that ended up unused must not linger
            if (store.Shortcuts.ByFolder(id).Count == 0) { try { folders.Delete(id); } catch (VeyraUIException) { } }
        return new PlanResult(outcome, createdIds.Count, outcome.Messages.Concat(messages).ToList());
    }
}
