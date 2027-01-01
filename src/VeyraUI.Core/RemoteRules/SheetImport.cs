using System.Globalization;
using System.Text;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Core.RemoteRules;

/// <summary>Turns the CSV exports of the rules spreadsheet (one file per tab) into a pack layer.</summary>
public static class SheetImport
{
    public static RulePack FromFolder(string folder, long version)
    {
        var pack = new RulePack { PackId = "remote", Version = version.ToString(CultureInfo.InvariantCulture) };
        foreach (var r in Rows(folder, "publishers", "id", "name", "aliases"))
            pack.Publishers.Add(new PackPublisher { Id = r["id"], Name = r["name"], Aliases = r["aliases"].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() });
        foreach (var r in Rows(folder, "platforms", "id", "name", "publisherId", "kind"))
            pack.Platforms.Add(new PackPlatform { Id = r["id"], Name = r["name"], PublisherId = Opt(r["publisherId"]), Kind = Opt(r["kind"]) ?? "game-platform" });
        foreach (var r in Rows(folder, "categories", "id", "tr", "en"))
            pack.Categories.Add(new PackCategory { Id = r["id"], Names = new() { ["tr"] = r["tr"], ["en"] = r["en"] } });
        foreach (var r in Rows(folder, "apps", "id", "name", "publisherId", "categoryId", "platformId", "kind"))
            pack.Apps.Add(new PackApp { Id = r["id"], Name = r["name"], PublisherId = Opt(r["publisherId"]), CategoryId = Opt(r["categoryId"]), PlatformId = Opt(r["platformId"]), Kind = Opt(r["kind"]) ?? "program" });

        // rows with the same owner, ownerId and group are one rule: all of its conditions must hold
        foreach (var rule in Rows(folder, "rules", "owner", "ownerId", "group", "weight", "field", "op", "value").GroupBy(r => (r["owner"], r["ownerId"], r["group"])))
        {
            var (owner, id, group) = rule.Key;
            if (!double.TryParse(rule.First()["weight"].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var weight))
                throw new FormatException($"rules.csv: bad weight for {owner} {id} {group}");
            var packRule = new PackRule { Weight = weight, All = rule.Select(r => new Condition { Field = r["field"], Op = r["op"], Value = r["value"] }).ToList() };
            var app = owner == "app" ? pack.Apps.FirstOrDefault(a => a.Id == id) : null;
            var platform = owner is "platform" or "platform-game" ? pack.Platforms.FirstOrDefault(p => p.Id == id) : null;
            if (app != null) app.Rules.Add(packRule);
            else if (platform != null) (owner == "platform" ? platform.Rules : platform.GameRules).Add(packRule);
            else throw new FormatException($"rules.csv: '{owner}' '{id}' is not defined in this spreadsheet");
        }
        return pack;
    }

    private static string? Opt(string s) => s.Length == 0 ? null : s;

    private static IEnumerable<Dictionary<string, string>> Rows(string folder, string name, params string[] columns)
    {
        var file = Path.Combine(folder, name + ".csv");
        if (!File.Exists(file)) yield break;
        var rows = Parse(File.ReadAllText(file, Encoding.UTF8));
        if (rows.Count == 0) yield break;
        var header = rows[0].Select(h => h.Trim()).ToList();
        var missing = columns.Where(c => !header.Contains(c)).ToList();
        if (missing.Count > 0) throw new FormatException($"{name}.csv: missing column(s) {string.Join(", ", missing)}");
        foreach (var row in rows.Skip(1))
        {
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            yield return columns.ToDictionary(c => c, c => header.IndexOf(c) is var i && i < row.Count ? row[i].Trim() : "");
        }
    }

    /// <summary>RFC 4180: quoted fields may contain commas, quotes ("") and line breaks.</summary>
    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n') { row.Add(field.ToString()); field.Clear(); rows.Add(row); row = new(); }
            else if (c != '\r' && c != '\uFEFF') field.Append(c);
        }
        if (quoted) throw new FormatException("CSV: a quoted field is not closed.");
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }
}
