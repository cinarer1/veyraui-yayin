using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

public static class ConditionMatcher
{
    private static readonly ConcurrentDictionary<string, Regex> Cache = new();
    private static readonly HashSet<string> PathFields = new() { "targetPath", "workingDir", "iconPath", "installedLocation" };

    public static bool TryCompile(string pattern, out string error)
    {
        try { _ = Compile(pattern); error = ""; return true; }
        catch (ArgumentException e) { error = e.Message; return false; }
    }

    private static Regex Compile(string pattern) => Cache.GetOrAdd(pattern, p =>
        new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));

    public static bool Matches(Condition c, ShortcutFacts f)
    {
        var actual = f.Get(c.Field);
        var isPath = PathFields.Contains(c.Field);
        var expected = isPath ? c.Value.Replace('/', '\\').ToLowerInvariant() : c.Value;

        if (actual == null) return c.Op is "notEquals" or "notContains";
        try
        {
            if (c.Op == "regex") return Compile(c.Value).IsMatch(actual);
            var a = isPath ? actual : Names.Fold(actual);
            var e = isPath ? expected : Names.Fold(expected);
            return c.Op switch
            {
                "equals" => a == e,
                "notEquals" => a != e,
                "contains" => a.Contains(e, StringComparison.Ordinal),
                "notContains" => !a.Contains(e, StringComparison.Ordinal),
                "startsWith" => a.StartsWith(e, StringComparison.Ordinal),
                "endsWith" => a.EndsWith(e, StringComparison.Ordinal),
                _ => false,
            };
        }
        catch (RegexMatchTimeoutException) { return false; }
    }

    public static bool Matches(PackRule r, ShortcutFacts f) => r.All.Count > 0 && r.All.All(c => Matches(c, f));

    public static string Describe(PackRule r) => string.Join(" AND ", r.All.Select(c => $"{c.Field} {c.Op} {c.Value}"));
}
