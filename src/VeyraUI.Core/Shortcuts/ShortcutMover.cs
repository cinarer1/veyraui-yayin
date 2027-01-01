using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Shortcuts;

public sealed record MoveRequest(long ShortcutId, long FolderId);

public sealed record MoveOutcome(Guid BatchId, int Moved, int Failed, int Skipped, string? BackupId, IReadOnlyList<string> Messages);

/// <summary>
/// Moves shortcut FILES into the real folders that mirror the folder tree, with a pre-move backup, a write-ahead journal,
/// and a database that always follows what really happened on disk. Never touches what a shortcut points to.
/// </summary>
public sealed class ShortcutMover(IStore store, SafeMover journal, BackupService backup, string desktopRoot)
{
    private const string MetaId = "shortcutId", MetaPrevLoc = "prevLocation", MetaPrevFolder = "prevFolderId", MetaNewFolder = "newFolderId";

    public MoveOutcome Move(IReadOnlyList<MoveRequest> requests, string description)
    {
        var messages = new List<string>();
        var skipped = 0;
        var ops = new List<MoveOp>();
        var folders = new FolderService(store);

        foreach (var r in requests)
        {
            var sc = store.Shortcuts.Get(r.ShortcutId);
            if (sc == null) { skipped++; messages.Add($"Shortcut #{r.ShortcutId} not found."); continue; }
            if (sc.Status != ShortcutStatus.Present) { skipped++; messages.Add($"{sc.FileName}: file is missing, skipped."); continue; }
            if (sc.IsShared) { skipped++; messages.Add($"{sc.FileName}: shared (Public Desktop) shortcuts need administrator permission; not supported yet, skipped."); continue; }

            string destDir;
            try { destDir = folders.GetFullPath(desktopRoot, r.FolderId); }
            catch (VeyraUIException e) { skipped++; messages.Add($"{sc.FileName}: {e.Message}"); continue; }

            var dest = Path.Combine(destDir, sc.FileName);
            if (string.Equals(Path.GetDirectoryName(sc.Path), destDir, StringComparison.OrdinalIgnoreCase)) { skipped++; messages.Add($"{sc.FileName}: already in that folder."); continue; }

            ops.Add(new MoveOp(sc.Path, dest, new Dictionary<string, string>
            {
                [MetaId] = sc.Id.ToString(),
                [MetaPrevLoc] = sc.Location,
                [MetaPrevFolder] = sc.FolderId?.ToString() ?? "",
                [MetaNewFolder] = r.FolderId.ToString(),
            }));
        }

        if (ops.Count == 0) return new MoveOutcome(Guid.Empty, 0, 0, skipped, null, messages);

        var snap = backup.Snapshot(ops.Select(o => o.Source), description);   // 1) safety copy
        var batch = journal.ExecuteOps(ops, description);                       // 2) journaled move
        messages.AddRange(batch.Entries.Where(e => e.State is EntryState.Failed or EntryState.Skipped).Select(e => $"{Path.GetFileName(e.Source)}: {e.Error}"));
        messages.AddRange(Reconcile(batch));                                    // 3) database follows disk
        return new MoveOutcome(batch.Id, batch.Count(EntryState.Done), batch.Count(EntryState.Failed), skipped + batch.Count(EntryState.Skipped), snap.Id, messages);
    }

    public MoveOutcome Undo(Guid batchId)
    {
        var batch = journal.Undo(batchId);
        var messages = batch.Entries.Where(e => e.State == EntryState.Failed).Select(e => $"{Path.GetFileName(e.Source)}: {e.Error}").ToList();
        store.InTransaction(() =>
        {
            foreach (var e in batch.Entries.Where(x => x.State == EntryState.RolledBack))
            {
                if (!e.Meta.TryGetValue(MetaId, out var idText) || !long.TryParse(idText, out var id)) continue;
                var rec = store.Shortcuts.Get(id);
                if (rec == null) continue;
                long? prevFolder = e.Meta.TryGetValue(MetaPrevFolder, out var pf) && long.TryParse(pf, out var pfv) ? pfv : null;
                store.Shortcuts.Update(rec with
                {
                    Path = e.Source, PathKey = PathUtil.Key(e.Source), Location = e.Meta.GetValueOrDefault(MetaPrevLoc) ?? rec.Location, FolderId = prevFolder,
                });
            }
        });
        return new MoveOutcome(batchId, 0, batch.Count(EntryState.Failed), 0, null, messages);
    }

    /// <summary>Makes the database match every completed entry of a batch. Idempotent; also used after crash recovery.</summary>
    public IReadOnlyList<string> Reconcile(JournalBatch batch)
    {
        var messages = new List<string>();
        foreach (var e in batch.Entries.Where(x => x.State == EntryState.Done))
        {
            if (!e.Meta.TryGetValue(MetaId, out var idText) || !long.TryParse(idText, out var id)) continue;
            try
            {
                store.InTransaction(() =>
                {
                    var rec = store.Shortcuts.Get(id);
                    if (rec == null) return;
                    long? folder = e.Meta.TryGetValue(MetaNewFolder, out var nf) && long.TryParse(nf, out var nfv) ? nfv : null;
                    store.Shortcuts.Update(rec with { Path = e.Destination, PathKey = PathUtil.Key(e.Destination), Location = ShortcutLocations.Managed, FolderId = folder });
                });
            }
            catch (StoreException ex)
            {
                messages.Add($"{Path.GetFileName(e.Destination)}: file was moved but the database could not be updated ({ex.Kind}); a rescan will repair it.");
            }
        }
        return messages;
    }
}
