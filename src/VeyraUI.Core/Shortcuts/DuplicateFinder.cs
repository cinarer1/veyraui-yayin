using System.Text.RegularExpressions;

namespace VeyraUI.Core.Shortcuts;

public sealed record ShortcutIdentity(string Path, string? Target, string? Arguments, string? WorkingDir);

public sealed record DuplicateGroup(IReadOnlyList<ShortcutIdentity> Items, bool WorkingDirMatches);

public static partial class DuplicateFinder
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Ws();

    private static string NormArgs(string? a) => PathUtil.NormalizeArgs(a);

    /// <summary>
    /// Shortcuts are probable duplicates only if target AND arguments match.
    /// Same target with different arguments are deliberately NOT duplicates.
    /// </summary>
    public static IReadOnlyList<DuplicateGroup> Find(IEnumerable<ShortcutIdentity> items)
    {
        var groups = items
            .Where(i => !string.IsNullOrWhiteSpace(i.Target))
            .GroupBy(i => PathUtil.Key(i.Target) + "\u0001" + NormArgs(i.Arguments))
            .Where(g => g.Count() > 1);

        return groups
            .Select(g => new DuplicateGroup(
                g.ToList(),
                g.Select(i => PathUtil.Key(i.WorkingDir)).Distinct().Count() == 1))
            .ToList();
    }
}
