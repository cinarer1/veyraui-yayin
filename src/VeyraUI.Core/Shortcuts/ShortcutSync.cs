using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Shortcuts;

public sealed record SyncSummary(int Added, int Updated, int Unchanged, int MarkedMissing, int Relocated, int Reappeared);

/// <summary>Brings the database in line with a scan result while keeping the user's assignments (app, folder).</summary>
public sealed class ShortcutSync(IStore store, Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);

    public SyncSummary Apply(ScanResult scan)
    {
        int added = 0, updated = 0, unchanged = 0, missing = 0, relocated = 0, reappeared = 0;
        store.InTransaction(() =>
        {
            var now = _now();
            var existing = store.Shortcuts.List().ToDictionary(r => r.PathKey);
            var seen = new HashSet<string>();
            var newItems = new List<ScannedShortcut>();

            foreach (var s in scan.Items)
            {
                var key = PathUtil.Key(s.Path);
                seen.Add(key);
                if (!existing.TryGetValue(key, out var rec)) { newItems.Add(s); continue; }

                var candidate = rec with
                {
                    Path = s.Path, FileName = s.FileName, Kind = s.Kind, Location = s.Location, IsShared = s.IsShared,
                    Fingerprint = s.Fingerprint, Target = s.Target, Arguments = s.Arguments, WorkingDir = s.WorkingDir,
                    IconPath = s.IconPath, IconIndex = s.IconIndex, Url = s.Url, Status = ShortcutStatus.Present,
                };
                if (candidate != rec)
                {
                    store.Shortcuts.Update(candidate with { LastSeenUtc = now });
                    if (rec.Status == ShortcutStatus.Missing) reappeared++; else updated++;
                }
                else { store.Shortcuts.Update(rec with { LastSeenUtc = now }); unchanged++; }
            }

            // Files we could not read are not "gone"; do not mark them missing.
            var unreadable = scan.Problems.Select(p => PathUtil.Key(p.Path)).ToHashSet();
            var scannedNames = scan.ScannedLocations.ToHashSet();
            var vanished = existing.Values
                .Where(r => r.Status == ShortcutStatus.Present && !seen.Contains(r.PathKey) && !unreadable.Contains(r.PathKey) && scannedNames.Contains(r.Location))
                .ToList();

            // A vanished record + exactly one new file with the same fingerprint = the user moved it by hand.
            foreach (var group in vanished.GroupBy(v => v.Fingerprint).ToList())
            {
                var candidates = newItems.Where(n => n.Fingerprint == group.Key).ToList();
                if (group.Count() == 1 && candidates.Count == 1)
                {
                    var v = group.Single(); var n = candidates[0];
                    store.Shortcuts.Update(v with
                    {
                        PathKey = PathUtil.Key(n.Path), Path = n.Path, FileName = n.FileName, Location = n.Location, IsShared = n.IsShared,
                        Target = n.Target, Arguments = n.Arguments, WorkingDir = n.WorkingDir, IconPath = n.IconPath, IconIndex = n.IconIndex, Url = n.Url,
                        Status = ShortcutStatus.Present, LastSeenUtc = now,
                    });
                    newItems.Remove(n);
                    vanished.Remove(v);
                    relocated++;
                }
            }

            foreach (var n in newItems)
            {
                store.Shortcuts.Add(new ShortcutRecord(0, PathUtil.Key(n.Path), n.Path, n.FileName, n.Kind, n.Location, n.IsShared, n.Fingerprint,
                    n.Target, n.Arguments, n.WorkingDir, n.IconPath, n.IconIndex, n.Url, null, null, ShortcutStatus.Present, now, now));
                added++;
            }
            foreach (var v in vanished) { store.Shortcuts.Update(v with { Status = ShortcutStatus.Missing }); missing++; }
        });
        return new SyncSummary(added, updated, unchanged, missing, relocated, reappeared);
    }
}
