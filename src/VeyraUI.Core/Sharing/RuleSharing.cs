using System.Text.Json;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Sharing;

/// <summary>One rule in a shared file. Carries no shortcut names, folder names or user paths.</summary>
public sealed record SharedRule(string? App, string? Publisher, string? Platform, string? Category, string? Kind, string Field, string Op, string Value)
{
    public string Label => App ?? Publisher ?? Platform ?? Category ?? Value;
}

public sealed record ExportResult(string Json, IReadOnlyList<SharedRule> Rules, int Skipped);

public sealed record ImportPreview(IReadOnlyList<SharedRule> Rules, int Invalid, int Duplicates, int Covered);

/// <summary>
/// Export and import of taught rules. Only conditions that mean the same on another PC are written:
/// game-store addresses, distinctive EXE names and paths under Program Files. Everything else is left out.
/// </summary>
public static class RuleSharing
{
    public const string Format = "veyraui-rules";
    public const int MaxBytes = 1_000_000, MaxRules = 500;

    private static readonly string[] StoreSchemes = ["steam://", "com.epicgames.launcher://", "uplay://", "goggalaxy://", "battlenet://", "origin2://"];
    private static readonly string[] ProgramRoots = [@"c:\program files\", @"c:\program files (x86)\"];
    private static readonly HashSet<string> GenericExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "update.exe", "updater.exe", "launcher.exe", "setup.exe", "start.exe", "app.exe", "game.exe", "run.exe", "client.exe",
        "chrome.exe", "chrome_proxy.exe", "msedge.exe", "msedge_proxy.exe", "brave.exe", "opera.exe", "firefox.exe",
        "java.exe", "javaw.exe", "python.exe", "pythonw.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe",
        "explorer.exe", "rundll32.exe", "mmc.exe", "msiexec.exe", "control.exe",
    };

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true };

    private sealed record FileModel(string Format, int Version, List<SharedRule?>? Rules);

    public static ExportResult Export(IStore store)
    {
        var rules = new List<SharedRule>(); var skipped = 0;
        foreach (var r in Teaching.LoadRules(store))
        {
            var match = r.Conditions.Count == 1 ? Portable(store, r.Conditions[0]) : null;
            var shared = match == null ? null : new SharedRule(r.AppName, r.PublisherName, r.PlatformName, r.CategoryName, r.Kind?.ToString(), match.Field, match.Op, match.Value);
            // a rule that only picked a folder says nothing useful to somebody else
            if (shared == null || !IsValid(shared)) skipped++;
            else if (!rules.Contains(shared)) rules.Add(shared);
        }
        return new ExportResult(JsonSerializer.Serialize(new { format = Format, version = 1, rules }, Json), rules, skipped);
    }

    /// <summary>Reads a shared file and says what would be added. Changes nothing.</summary>
    public static ImportPreview Preview(IStore store, string json)
    {
        if (json.Length > MaxBytes) throw Bad();
        FileModel? file;
        try { file = JsonSerializer.Deserialize<FileModel>(json, Json); }
        catch (JsonException) { throw Bad(); }
        if (file is not { Version: 1, Rules: not null } || (file.Format != Format && file.Format != LegacyCompatibility.RulesFormat) || file.Rules.Count > MaxRules) throw Bad();

        var mine = Teaching.LoadRules(store);
        var shortcuts = store.Shortcuts.List().Where(s => s.Status == ShortcutStatus.Present).Select(FactsOf).ToList();
        var accepted = new List<SharedRule>(); int invalid = 0, duplicates = 0, covered = 0;
        foreach (var rule in file.Rules)
        {
            if (rule == null || !IsValid(rule)) { invalid++; continue; }
            var c = ToCondition(rule);
            if (accepted.Any(a => Same(ToCondition(a), c)) || mine.Any(m => m.Conditions.Count == 1 && Same(m.Conditions[0], c))) { duplicates++; continue; }
            // the user's own knowledge wins: never add a rule that would take over a shortcut they already taught
            if (shortcuts.Any(f => ConditionMatcher.Matches(c, f) && mine.Any(m => m.Conditions.All(x => ConditionMatcher.Matches(x, f))))) { covered++; continue; }
            accepted.Add(rule);
        }
        return new ImportPreview(accepted, invalid, duplicates, covered);
    }

    public static int Import(IStore store, ImportPreview preview, DateTimeOffset now)
    {
        store.InTransaction(() =>
        {
            foreach (var r in preview.Rules)
            {
                var (pub, plat, cat, app) = Teaching.ResolveEntities(store, r.App, r.Publisher, r.Platform, r.Category, now);
                var conditions = JsonSerializer.Serialize(new[] { ToCondition(r) }, Json);
                store.UserRules.Add(new UserRule(0, r.Label, conditions, pub, plat, cat, app, null, r.Kind, now));
            }
        });
        return preview.Rules.Count;
    }

    private static Condition? Portable(IStore store, Condition c)
    {
        if (c.Field == "url") return c;
        if (c.Field == "exeName") return c;
        if (c.Field == "targetPath")
        {
            if (ProgramRoots.Any(root => c.Value.StartsWith(root, StringComparison.OrdinalIgnoreCase))) return c;
            return c.Op == "equals" ? Exe(PathUtil.FileName(c.Value)) : null;
        }
        if (c.Field != "fingerprint") return null;
        var s = store.Shortcuts.ByFingerprint(c.Value).FirstOrDefault();
        if (s == null) return null;
        if (s.Url != null) return new Condition { Field = "url", Op = "equals", Value = s.Url };
        // arguments are what tells such shortcuts apart, and they may hold private values
        return s.Target != null && string.IsNullOrWhiteSpace(s.Arguments) ? Exe(PathUtil.FileName(s.Target)) : null;
    }

    private static Condition Exe(string name) => new() { Field = "exeName", Op = "equals", Value = name };

    private static bool IsValid(SharedRule r)
    {
        static bool Name(string? s) => s == null || (s.Trim().Length is > 0 and <= 80 && !s.Any(char.IsControl) && !s.Contains('\\'));
        if (!Name(r.App) || !Name(r.Publisher) || !Name(r.Platform) || !Name(r.Category)) return false;
        if (r.App == null && r.Publisher == null && r.Platform == null && r.Category == null) return false;
        if (r.Kind != null && !Enum.GetNames<EntryKind>().Contains(r.Kind)) return false;
        if (r.Value is not { Length: > 0 and <= 300 } v || v.Any(char.IsControl)) return false;
        return (r.Field, r.Op) switch
        {
            ("url", "equals") => StoreSchemes.Any(s => v.StartsWith(s, StringComparison.OrdinalIgnoreCase)),
            ("exeName", "equals") => v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && v.IndexOfAny(['\\', '/', ':']) < 0 && !GenericExes.Contains(v),
            // at least one folder below Program Files, so a rule can never cover every installed program
            ("targetPath", "equals" or "startsWith") => ProgramRoots.Any(root => v.StartsWith(root, StringComparison.OrdinalIgnoreCase) && v.Length > root.Length && v[root.Length..].Contains('\\')) && !v.Contains(@"\..\"),
            _ => false,
        };
    }

    private static Condition ToCondition(SharedRule r) => new() { Field = r.Field, Op = r.Op, Value = r.Value };
    private static bool Same(Condition a, Condition b) => a.Field == b.Field && a.Op == b.Op && a.Value.Equals(b.Value, StringComparison.OrdinalIgnoreCase);

    private static ShortcutFacts FactsOf(ShortcutRecord s)
        => new(s.FileName, s.Kind, s.Target, s.Arguments, s.WorkingDir, s.IconPath, s.Url, s.Fingerprint, null, null, null);

    private static VeyraUIException Bad() => new(VeyraUIError.InvalidRuleFile, "Not a VeyraUI rule file.");
}
