using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

// ------------------------------------------------------------------------------------------------
// Rule pack = pure data (JSON). New platforms, publishers and apps are added here, never in code.
// A pack contains NO logos or third-party artwork; icons come from the user's own installed programs.
// ------------------------------------------------------------------------------------------------

public sealed class Condition
{
    public string Field { get; set; } = "";
    public string Op { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class PackRule
{
    public double Weight { get; set; }
    public List<Condition> All { get; set; } = new();
}

public sealed class PackPublisher
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
}

public sealed class PackPlatform
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? PublisherId { get; set; }
    /// <summary>"game-platform" (stores/launchers whose games are listed) — default.</summary>
    public string Kind { get; set; } = "game-platform";
    /// <summary>Evidence that something belongs to this platform (e.g. lives in its install folder).</summary>
    public List<PackRule> Rules { get; set; } = new();
    /// <summary>Evidence that a shortcut launches a GAME through this platform (URL scheme, launch arguments...).</summary>
    public List<PackRule> GameRules { get; set; } = new();
}

public sealed class PackCategory
{
    public string Id { get; set; } = "";
    public Dictionary<string, string> Names { get; set; } = new();
    public string NameFor(string lang) => Names.TryGetValue(lang, out var n) ? n : Names.TryGetValue("en", out var e) ? e : Names.Values.FirstOrDefault() ?? Id;
}

public sealed class PackApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? PublisherId { get; set; }
    public string? CategoryId { get; set; }
    public string? PlatformId { get; set; }
    /// <summary>program | game | launcher | webapp</summary>
    public string Kind { get; set; } = "program";
    public List<PackRule> Rules { get; set; } = new();
}

public sealed class RulePack
{
    public int SchemaVersion { get; set; } = 1;
    public string PackId { get; set; } = "";
    public string Version { get; set; } = "";
    public string? MinAppVersion { get; set; }
    public List<PackPublisher> Publishers { get; set; } = new();
    public List<PackPlatform> Platforms { get; set; } = new();
    public List<PackCategory> Categories { get; set; } = new();
    public List<PackApp> Apps { get; set; } = new();
}

public sealed class PackException(IReadOnlyList<string> errors) : Exception("Rule pack is invalid: " + string.Join(" | ", errors.Take(5)) + (errors.Count > 5 ? $" (+{errors.Count - 5} more)" : ""))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public static class RulePackLoader
{
    public const int CurrentSchema = 1;
    public const int MaxRules = 20000;

    public static readonly string[] Fields =
    [
        "kind", "fileName", "exeName", "targetPath", "args", "workingDir", "iconPath", "url", "urlScheme",
        "company", "product", "description", "signer", "installedName", "installedPublisher", "installedLocation", "fingerprint",
    ];
    public static readonly string[] Ops = ["equals", "notEquals", "contains", "notContains", "startsWith", "endsWith", "regex"];
    public static readonly string[] AppKinds = ["program", "game", "launcher", "webapp"];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static RulePack Parse(string json)
    {
        try { return JsonSerializer.Deserialize<RulePack>(json, Json) ?? throw new PackException(["Empty pack."]); }
        catch (JsonException e) { throw new PackException([$"Not valid JSON: {e.Message}"]); }
    }

    /// <summary>Parses and validates. Throws <see cref="PackException"/> listing every problem.</summary>
    public static RulePack LoadValidated(string json)
    {
        var p = Parse(json);
        var errors = Validate(p);
        if (errors.Count > 0) throw new PackException(errors);
        return p;
    }

    public static RulePack LoadBuiltin()
    {
        var asm = typeof(RulePackLoader).Assembly;
        using var s = asm.GetManifestResourceStream("VeyraUI.Core.Packs.builtin.json") ?? throw new InvalidOperationException("Built-in pack is missing.");
        using var r = new StreamReader(s);
        return LoadValidated(r.ReadToEnd());
    }

    public static IReadOnlyList<string> Validate(RulePack p)
    {
        var e = new List<string>();
        if (p.SchemaVersion != CurrentSchema) e.Add($"Unsupported schemaVersion {p.SchemaVersion} (this app understands {CurrentSchema}).");
        if (string.IsNullOrWhiteSpace(p.PackId)) e.Add("packId is required.");
        if (string.IsNullOrWhiteSpace(p.Version)) e.Add("version is required.");

        void Ids(string what, IEnumerable<string> ids)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
            {
                if (string.IsNullOrWhiteSpace(id) || !Regex.IsMatch(id, "^[a-z0-9][a-z0-9._-]{0,63}$")) e.Add($"{what} id '{id}' must be 1-64 chars of a-z 0-9 . _ - (lower case).");
                else if (!seen.Add(id)) e.Add($"Duplicate {what} id '{id}'.");
            }
        }
        Ids("publisher", p.Publishers.Select(x => x.Id));
        Ids("platform", p.Platforms.Select(x => x.Id));
        Ids("category", p.Categories.Select(x => x.Id));
        Ids("app", p.Apps.Select(x => x.Id));

        var pubIds = p.Publishers.Select(x => x.Id).ToHashSet();
        var platIds = p.Platforms.Select(x => x.Id).ToHashSet();
        var catIds = p.Categories.Select(x => x.Id).ToHashSet();

        foreach (var x in p.Publishers) if (string.IsNullOrWhiteSpace(x.Name)) e.Add($"publisher '{x.Id}' has no name.");
        foreach (var x in p.Categories) if (x.Names.Count == 0 || x.Names.Values.Any(string.IsNullOrWhiteSpace)) e.Add($"category '{x.Id}' needs names (e.g. tr/en).");
        foreach (var x in p.Platforms)
        {
            if (string.IsNullOrWhiteSpace(x.Name)) e.Add($"platform '{x.Id}' has no name.");
            if (x.PublisherId != null && !pubIds.Contains(x.PublisherId)) e.Add($"platform '{x.Id}' references unknown publisher '{x.PublisherId}'.");
        }
        foreach (var x in p.Apps)
        {
            if (string.IsNullOrWhiteSpace(x.Name)) e.Add($"app '{x.Id}' has no name.");
            if (!AppKinds.Contains(x.Kind)) e.Add($"app '{x.Id}' has unknown kind '{x.Kind}'.");
            if (x.PublisherId != null && !pubIds.Contains(x.PublisherId)) e.Add($"app '{x.Id}' references unknown publisher '{x.PublisherId}'.");
            if (x.PlatformId != null && !platIds.Contains(x.PlatformId)) e.Add($"app '{x.Id}' references unknown platform '{x.PlatformId}'.");
            if (x.CategoryId != null && !catIds.Contains(x.CategoryId)) e.Add($"app '{x.Id}' references unknown category '{x.CategoryId}'.");
        }

        var all = p.Apps.SelectMany(a => a.Rules.Select(r => ($"app '{a.Id}'", r)))
            .Concat(p.Platforms.SelectMany(a => a.Rules.Concat(a.GameRules).Select(r => ($"platform '{a.Id}'", r)))).ToList();
        if (all.Count > MaxRules) e.Add($"Too many rules ({all.Count} > {MaxRules}).");
        foreach (var (owner, r) in all)
        {
            if (r.Weight is <= 0 or > 1) e.Add($"{owner}: rule weight must be in (0,1].");
            if (r.All.Count == 0) e.Add($"{owner}: a rule needs at least one condition.");
            foreach (var c in r.All)
            {
                if (!Fields.Contains(c.Field)) e.Add($"{owner}: unknown field '{c.Field}'.");
                if (!Ops.Contains(c.Op)) e.Add($"{owner}: unknown op '{c.Op}'.");
                if (string.IsNullOrEmpty(c.Value)) e.Add($"{owner}: empty value for {c.Field}.");
                else if (c.Value.Length > 300) e.Add($"{owner}: value too long for {c.Field}.");
                else if (c.Op == "regex" && !ConditionMatcher.TryCompile(c.Value, out var err)) e.Add($"{owner}: bad regex '{c.Value}': {err}");
            }
        }
        return e;
    }

    /// <summary>Later layers override earlier ones by id (whole entry replaced). Used for builtin &lt; remote packs.</summary>
    public static RulePack Merge(params RulePack[] layers)
    {
        var merged = new RulePack { PackId = string.Join("+", layers.Select(l => l.PackId)), Version = string.Join("+", layers.Select(l => l.Version)) };
        static void Upsert<T>(List<T> target, IEnumerable<T> source, Func<T, string> id)
        {
            foreach (var item in source)
            {
                var i = target.FindIndex(t => string.Equals(id(t), id(item), StringComparison.OrdinalIgnoreCase));
                if (i >= 0) target[i] = item; else target.Add(item);
            }
        }
        foreach (var l in layers)
        {
            Upsert(merged.Publishers, l.Publishers, x => x.Id);
            Upsert(merged.Platforms, l.Platforms, x => x.Id);
            Upsert(merged.Categories, l.Categories, x => x.Id);
            Upsert(merged.Apps, l.Apps, x => x.Id);
        }
        return merged;
    }

    /// <summary>Lower-cases, drops punctuation and legal-form words so "Adobe Inc." == "adobe".</summary>
    public static string NormalizeCompany(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray();
        var tokens = new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => !LegalWords.Contains(t));
        return string.Join(" ", tokens);
    }

    private static readonly HashSet<string> LegalWords = new(StringComparer.Ordinal)
    {
        "inc", "incorporated", "llc", "ltd", "limited", "gmbh", "corp", "corporation", "co", "company", "sa", "ab", "ag", "as",
        "bv", "sp", "z", "o", "oo", "pte", "sro", "s", "r", "lp", "the",
    };
}
