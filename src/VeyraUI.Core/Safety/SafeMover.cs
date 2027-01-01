using System.Security.Cryptography;

namespace VeyraUI.Core.Safety;

/// <summary>
/// Moves files with a write-ahead journal: never overwrites, verifies content hash after each move,
/// and can undo a whole batch or recover from a crash in the middle of one.
/// Only ever touches the exact source files it is given (shortcut files) — never their targets.
/// </summary>
public sealed record MoveOp(string Source, string Destination, IReadOnlyDictionary<string, string>? Meta = null);

public sealed class SafeMover(string journalDir)
{
    public string JournalDir { get; } = journalDir;

    public static string HashFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    public JournalBatch Execute(IEnumerable<(string Source, string Destination)> ops, string description = "")
        => ExecuteOps(ops.Select(o => new MoveOp(o.Source, o.Destination)), description);

    public JournalBatch ExecuteOps(IEnumerable<MoveOp> ops, string description = "")
    {
        var batch = new JournalBatch { Description = description };
        foreach (var op in ops)
        {
            var (src, dst) = (op.Source, op.Destination);
            var e = new JournalEntry { Source = src, Destination = dst };
            if (op.Meta != null) foreach (var (k, v) in op.Meta) e.Meta[k] = v;
            if (!File.Exists(src)) { e.State = EntryState.Skipped; e.Error = "Source file not found."; }
            else
            {
                try { e.Sha256 = HashFile(src); }
                catch (Exception ex) { e.State = EntryState.Failed; e.Error = "Cannot read source: " + ex.Message; }
            }
            batch.Entries.Add(e);
        }

        JournalIo.Save(JournalDir, batch); // write-ahead: plan is on disk before anything moves

        foreach (var e in batch.Entries.Where(x => x.State == EntryState.Pending))
        {
            try
            {
                if (File.Exists(e.Destination) || Directory.Exists(e.Destination))
                {
                    e.State = EntryState.Failed;
                    e.Error = "Destination already exists (refusing to overwrite).";
                }
                else
                {
                    var destDir = Path.GetDirectoryName(e.Destination)!;
                    foreach (var created in CreateDirectoryTracked(destDir)) batch.CreatedDirectories.Add(created);
                    File.Move(e.Source, e.Destination, overwrite: false);

                    if (!string.Equals(HashFile(e.Destination), e.Sha256, StringComparison.Ordinal))
                    {
                        File.Move(e.Destination, e.Source, overwrite: false);
                        e.State = EntryState.Failed;
                        e.Error = "Content hash mismatch after move; move was reverted.";
                    }
                    else e.State = EntryState.Done;
                }
            }
            catch (Exception ex)
            {
                e.State = EntryState.Failed;
                e.Error = ex.Message;
            }
            JournalIo.Save(JournalDir, batch);
        }

        batch.Completed = true;
        JournalIo.Save(JournalDir, batch);
        return batch;
    }

    public sealed record DirectoryBatchResult(JournalBatch Batch, IReadOnlyList<string> Created, IReadOnlyList<string> AlreadyThere, IReadOnlyList<string> Conflicts);

    /// <summary>
    /// Creates empty folders. Folders that already exist are adopted (never recorded, so undo can never remove them);
    /// a FILE with the same name is reported as a conflict. Only folders created here are removed again on undo, and only if still empty.
    /// </summary>
    public DirectoryBatchResult CreateDirectories(IEnumerable<string> directories, string description = "")
    {
        var batch = new JournalBatch { Kind = "folders", Description = description };
        JournalIo.Save(JournalDir, batch);
        var created = new List<string>(); var there = new List<string>(); var conflicts = new List<string>();
        foreach (var dir in directories.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d.Length))
        {
            try
            {
                if (File.Exists(dir)) { conflicts.Add(dir); continue; }
                if (Directory.Exists(dir)) { there.Add(dir); continue; }
                foreach (var made in CreateDirectoryTracked(dir)) { batch.CreatedDirectories.Add(made); }
                created.Add(dir);
                JournalIo.Save(JournalDir, batch);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { conflicts.Add($"{dir} ({e.Message})"); }
        }
        batch.Completed = true;
        JournalIo.Save(JournalDir, batch);
        return new DirectoryBatchResult(batch, created, there, conflicts);
    }

    public JournalBatch Undo(Guid batchId)
    {
        var batch = JournalIo.Load(JournalDir, batchId);
        foreach (var e in Enumerable.Reverse(batch.Entries).Where(x => x.State == EntryState.Done))
        {
            try
            {
                if (!File.Exists(e.Destination)) { e.Error = "Moved file no longer exists at its new location."; e.State = EntryState.Failed; }
                else if (File.Exists(e.Source) || Directory.Exists(e.Source))
                {
                    e.Error = "Original location is occupied (refusing to overwrite).";
                    e.State = EntryState.Failed;
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(e.Source)!);
                    File.Move(e.Destination, e.Source, overwrite: false);
                    e.State = EntryState.RolledBack;
                    e.Error = null;
                }
            }
            catch (Exception ex) { e.State = EntryState.Failed; e.Error = ex.Message; }
            JournalIo.Save(JournalDir, batch);
        }

        // Remove only directories we created, deepest first, and only if they are empty.
        foreach (var d in batch.CreatedDirectories.OrderByDescending(p => p.Length).ToList())
        {
            try
            {
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                {
                    Directory.Delete(d);
                    batch.CreatedDirectories.Remove(d);
                }
            }
            catch (IOException) { }
        }
        JournalIo.Save(JournalDir, batch);
        return batch;
    }

    /// <summary>Resolves batches that were interrupted (crash / power loss) by inspecting the real file state.</summary>
    public IReadOnlyList<JournalBatch> RecoverIncomplete()
    {
        var fixedBatches = new List<JournalBatch>();
        foreach (var b in ListBatches().Where(x => !x.Completed))
        {
            foreach (var e in b.Entries.Where(x => x.State == EntryState.Pending))
            {
                var srcExists = File.Exists(e.Source);
                var dstExists = File.Exists(e.Destination);
                if (srcExists && !dstExists) { e.State = EntryState.Skipped; e.Error = "Interrupted before this move; nothing changed."; }
                else if (!srcExists && dstExists && HashFile(e.Destination) == e.Sha256) e.State = EntryState.Done;
                else { e.State = EntryState.Failed; e.Error = "Inconsistent state after interruption; manual check needed."; }
            }
            b.Completed = true;
            JournalIo.Save(JournalDir, b);
            fixedBatches.Add(b);
        }
        return fixedBatches;
    }

    public JournalBatch Load(Guid id) => JournalIo.Load(JournalDir, id);

    public IReadOnlyList<JournalBatch> ListBatches()
    {
        if (!Directory.Exists(JournalDir)) return [];
        var list = new List<JournalBatch>();
        foreach (var f in Directory.EnumerateFiles(JournalDir, "batch-*.json"))
        {
            try { list.Add(System.Text.Json.JsonSerializer.Deserialize<JournalBatch>(File.ReadAllText(f), JournalIo.Options)!); }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException) { }
        }
        return list.OrderBy(b => b.CreatedUtc).ToList();
    }

    private static List<string> CreateDirectoryTracked(string dir)
    {
        var missing = new List<string>();
        var cur = dir;
        while (!string.IsNullOrEmpty(cur) && !Directory.Exists(cur))
        {
            missing.Add(cur);
            cur = Path.GetDirectoryName(cur);
        }
        Directory.CreateDirectory(dir);
        return missing;
    }
}
