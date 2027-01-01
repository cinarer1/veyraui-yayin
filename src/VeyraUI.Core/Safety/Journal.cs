using System.Text.Json;
using System.Text.Json.Serialization;

namespace VeyraUI.Core.Safety;

public enum EntryState { Pending, Done, Skipped, Failed, RolledBack }

public sealed class JournalEntry
{
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    public string? Sha256 { get; set; }
    public EntryState State { get; set; } = EntryState.Pending;
    public string? Error { get; set; }
    /// <summary>Free-form data the caller needs for undo/reconcile (e.g. shortcut id, previous location).</summary>
    public Dictionary<string, string> Meta { get; set; } = new();
}

public sealed class JournalBatch
{
    public int SchemaVersion { get; set; } = 1;
    public string Kind { get; set; } = "move";
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string Description { get; set; } = "";
    public List<JournalEntry> Entries { get; set; } = new();
    public List<string> CreatedDirectories { get; set; } = new();
    public bool Completed { get; set; }

    public int Count(EntryState s) => Entries.Count(e => e.State == s);
}

internal static class JournalIo
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Atomic write: temp file + replace, so a crash never leaves a half-written journal.</summary>
    public static void Save(string dir, JournalBatch b)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"batch-{b.Id:N}.json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(b, Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static JournalBatch Load(string dir, Guid id)
        => JsonSerializer.Deserialize<JournalBatch>(File.ReadAllText(Path.Combine(dir, $"batch-{id:N}.json")), Options)
           ?? throw new InvalidDataException("Empty journal.");
}
