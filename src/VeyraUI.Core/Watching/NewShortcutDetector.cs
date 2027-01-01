using System.Text.Json;

namespace VeyraUI.Core.Watching;

/// <summary>
/// Tells which shortcuts appeared on the desktop since the last look. Only reads file names: it never opens the
/// database and never touches a shortcut, so it is safe to run while anything else is going on.
/// </summary>
public sealed class NewShortcutDetector(IReadOnlyList<string> folders, string stateFile)
{
    private HashSet<string>? _seen = Load(stateFile);

    /// <summary>Full paths that were not there last time. The very first look only records what exists.</summary>
    public IReadOnlyList<string> Check()
    {
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(folder))
                    if (IsShortcut(f)) current.Add(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // an unreachable folder (OneDrive, permissions) keeps its old entries, so they are not "new" later
                if (_seen != null) current.UnionWith(_seen.Where(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase)));
            }
        }
        var added = _seen == null ? new List<string>() : current.Where(p => !_seen.Contains(p)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (_seen == null || !_seen.SetEquals(current)) Save(current);
        _seen = current;
        return added;
    }

    public static bool IsShortcut(string path)
        => path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    private static HashSet<string>? Load(string file)
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file))?.ToHashSet(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Save(HashSet<string> set)
    {
        try { File.WriteAllText(stateFile, JsonSerializer.Serialize(set)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // worst case: told twice
    }
}
