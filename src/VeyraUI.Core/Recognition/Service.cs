using System.Text.RegularExpressions;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

public sealed class ClassificationContext
{
    public IReadOnlyList<InstalledGame> Games { get; init; } = [];
    public InstalledAppIndex? Apps { get; init; }
    public IExeInfoProvider? Exe { get; init; }
    /// <summary>Probes a folder for an Epic ".egstore" game marker (default: <see cref="EpicLocator.TryReadEgStore"/>).</summary>
    public Func<string, InstalledGame?> EgStore { get; init; } = EpicLocator.TryReadEgStore;
}

public sealed record ClassifiedShortcut(ScannedShortcut Shortcut, ShortcutFacts Facts, Classification Result);

public static class FactsBuilder
{
    public static ShortcutFacts Build(ScannedShortcut s, ClassificationContext ctx)
    {
        var exe = s is { Kind: Model.ShortcutKind.Lnk, Target: not null } ? ctx.Exe?.Read(s.Target) : null;
        var installed = ctx.Apps?.Find(s.Target, s.IconPath);

        var games = ctx.Games;
        var extra = ProbeEpic(s, ctx);
        if (extra != null) games = [.. games, extra];

        var launcher = GameMatcher.Match(s.Target, s.Url, games, s.Arguments, s.IconPath);
        return new ShortcutFacts(s.FileName, s.Kind, s.Target, s.Arguments, s.WorkingDir, s.IconPath, s.Url, s.Fingerprint, exe, installed, launcher);
    }

    /// <summary>Walks up (at most 3 levels) from the target/icon folder looking for an Epic ".egstore" marker.</summary>
    private static InstalledGame? ProbeEpic(ScannedShortcut s, ClassificationContext ctx)
    {
        foreach (var p in new[] { s.Target, s.IconPath })
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            var dir = p.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            for (var i = 0; i < 4; i++)
            {
                dir = Path.GetDirectoryName(dir) ?? "";
                if (dir.Length <= 3) break;
                var g = ctx.EgStore(dir);
                if (g != null) return g;
            }
        }
        return null;
    }
}

public sealed class ClassificationService(RecognitionEngine engine, ClassificationContext ctx)
{
    public ClassifiedShortcut Classify(ScannedShortcut s)
    {
        var facts = FactsBuilder.Build(s, ctx);
        return new ClassifiedShortcut(s, facts, engine.Classify(facts));
    }

    public IReadOnlyList<ClassifiedShortcut> ClassifyAll(IEnumerable<ScannedShortcut> items) => items.Select(Classify).ToList();
}

public sealed record SameAppGroup(IReadOnlyList<ClassifiedShortcut> Items, string Strength, string Reason);

/// <summary>Finds several shortcuts that probably open the same program (different from exact duplicates: those share target + arguments).</summary>
public static partial class SameAppFinder
{
    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NonAlnum();

    private static string Squash(string name) => NonAlnum().Replace(Path.GetFileNameWithoutExtension(name).ToLowerInvariant(), "");

    public static IReadOnlyList<SameAppGroup> Find(IReadOnlyList<ClassifiedShortcut> items)
    {
        var parent = Enumerable.Range(0, items.Count).ToArray();
        int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        void Union(int a, int b) => parent[Root(a)] = Root(b);
        var strong = new HashSet<int>();
        var reasons = new Dictionary<int, string>();

        // Strong: the launcher/app record is the same.
        var byKey = new Dictionary<string, List<int>>();
        for (var i = 0; i < items.Count; i++)
        {
            var c = items[i];
            string? key = c.Facts.Launcher is { } l ? $"game:{l.Game.Platform}:{l.Game.Id}".ToLowerInvariant()
                : c.Result is { AppId: not null, IsUnknown: false } ? "app:" + c.Result.AppId : null;
            if (key == null) continue;
            if (!byKey.TryGetValue(key, out var list)) byKey[key] = list = new();
            list.Add(i);
        }
        foreach (var (key, list) in byKey)
            for (var j = 1; j < list.Count; j++) { Union(list[0], list[j]); strong.Add(list[0]); reasons[list[0]] = "same installed program (" + key.Split(':')[0] + ")"; }

        // Weak: very similar names AND (same platform/publisher OR one of them is broken).
        for (var a = 0; a < items.Count; a++)
            for (var b = a + 1; b < items.Count; b++)
            {
                if (Root(a) == Root(b)) continue;
                string x = Squash(items[a].Shortcut.FileName), y = Squash(items[b].Shortcut.FileName);
                var (shortS, longS) = x.Length <= y.Length ? (x, y) : (y, x);
                if (shortS.Length < 6 || !longS.Contains(shortS)) continue;
                var ra = items[a].Result; var rb = items[b].Result;
                var related = (ra.PlatformName != null && ra.PlatformName == rb.PlatformName) || (ra.PublisherName != null && ra.PublisherName == rb.PublisherName);
                var broken = items[a].Shortcut.TargetMissing || items[b].Shortcut.TargetMissing;
                if (!related && !broken) continue;
                Union(a, b);
                reasons[Root(a)] = "very similar names" + (broken ? " (one is broken)" : "");
            }

        return Enumerable.Range(0, items.Count).GroupBy(Root).Where(g => g.Count() > 1)
            .Select(g =>
            {
                var members = g.Select(i => items[i]).ToList();
                var isStrong = g.Any(strong.Contains) && byKey.Values.Any(v => v.Count > 1 && v.All(i => g.Contains(i)));
                var reason = reasons.TryGetValue(g.First(), out var r) ? r : reasons.Values.FirstOrDefault() ?? "";
                return new SameAppGroup(members, isStrong ? "same-program" : "probable", reason);
            })
            .Where(g => g.Items.Select(i => i.Shortcut.Fingerprint).Distinct().Count() > 1)   // identical fingerprints are plain duplicates, reported elsewhere
            .ToList();
    }
}

public static partial class DemoDetector
{
    [GeneratedRegex(@"\b(demo|prologue|playtest|free sample|trial)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Rx();

    public static bool IsDemo(string? name) => !string.IsNullOrWhiteSpace(name) && Rx().IsMatch(name);
}
