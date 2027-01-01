using System.Security.Cryptography;
using System.Text.Json;

namespace VeyraUI.Core.Safety;

public sealed record BackupEntry(string OriginalPath, string StoredName, string Sha256);

public sealed class BackupManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public string Label { get; set; } = "";
    public List<BackupEntry> Entries { get; set; } = new();
}

public sealed record RestoreResult(int Restored, int SkippedExisting, int Failed, IReadOnlyList<string> Messages);

/// <summary>
/// Copies shortcut files into a snapshot folder before a batch operation, and can restore them later.
/// Restore never overwrites an existing file.
/// </summary>
public sealed class BackupService(string root, Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public BackupManifest Snapshot(IEnumerable<string> files, string label)
    {
        var now = _now();
        var m = new BackupManifest
        {
            Id = $"{now.UtcDateTime:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            CreatedUtc = now,
            Label = label,
        };
        var dir = Path.Combine(root, m.Id, "files");
        Directory.CreateDirectory(dir);
        var i = 0;
        foreach (var f in files.Where(File.Exists))
        {
            var stored = $"{i++:D4}_{Path.GetFileName(f)}";
            var dest = Path.Combine(dir, stored);
            File.Copy(f, dest, overwrite: false);
            m.Entries.Add(new BackupEntry(f, stored, Hash(dest)));
        }
        var manifestPath = Path.Combine(root, m.Id, "manifest.json");
        var tmp = manifestPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(m, Json));
        File.Move(tmp, manifestPath, overwrite: true);
        return m;
    }

    public RestoreResult Restore(string id)
    {
        var m = Load(id) ?? throw new FileNotFoundException("Backup not found: " + id);
        int restored = 0, skipped = 0, failed = 0;
        var msgs = new List<string>();
        foreach (var e in m.Entries)
        {
            var stored = Path.Combine(root, id, "files", e.StoredName);
            try
            {
                if (!File.Exists(stored) || Hash(stored) != e.Sha256) { failed++; msgs.Add($"Backup copy damaged or missing: {e.StoredName}"); continue; }
                if (File.Exists(e.OriginalPath)) { skipped++; msgs.Add($"Already exists, left untouched: {e.OriginalPath}"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(e.OriginalPath)!);
                File.Copy(stored, e.OriginalPath, overwrite: false);
                restored++;
            }
            catch (Exception ex) { failed++; msgs.Add($"{e.OriginalPath}: {ex.Message}"); }
        }
        return new RestoreResult(restored, skipped, failed, msgs);
    }

    public BackupManifest? Load(string id)
    {
        var p = Path.Combine(root, id, "manifest.json");
        return File.Exists(p) ? JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(p)) : null;
    }

    public IReadOnlyList<BackupManifest> List()
    {
        if (!Directory.Exists(root)) return [];
        var list = new List<BackupManifest>();
        foreach (var d in Directory.EnumerateDirectories(root))
        {
            try { var m = Load(Path.GetFileName(d)); if (m != null) list.Add(m); }
            catch (Exception e) when (e is JsonException or IOException) { }
        }
        return list.OrderByDescending(m => m.CreatedUtc).ToList();
    }

    /// <summary>Keeps the newest <paramref name="keep"/> snapshots and deletes the rest. Returns how many were removed.</summary>
    public int Prune(int keep)
    {
        var old = List().Skip(Math.Max(keep, 0)).ToList();
        foreach (var m in old) Directory.Delete(Path.Combine(root, m.Id), recursive: true);
        return old.Count;
    }

    private static string Hash(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }
}
