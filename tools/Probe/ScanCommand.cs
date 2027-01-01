using System.Text.Json;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Shortcuts;

namespace VeyraUI.Probe;

public sealed record ScanItem(
    string Location, string FileName, string Kind,
    string? Target, string? Arguments, string? WorkingDir, string? IconPath, int IconIndex, bool HasIdList,
    bool? TargetExists, string? Url, string? UrlPlatformHint,
    string? Company, string? Product, string? Description, string? Signer,
    string? MatchedPlatform, string? MatchedGame, string? MatchEvidence, double? MatchConfidence,
    string? Error);

public static class ScanCommand
{
    public static int Run(string outDir, Redactor red)
    {
        var desk = KnownFolders.Desktop();
        var pub = KnownFolders.PublicDesktop();
        var legacy = KnownFolders.LegacyDesktop();

        Console.WriteLine("=== MASAÜSTÜ KONUMLARI ===");
        Console.WriteLine($"Kullanıcı masaüstü (Windows'un bildirdiği): {desk}");
        Console.WriteLine($"Ortak masaüstü                            : {pub}");
        Console.WriteLine($"Klasik %USERPROFILE%\\Desktop              : {legacy}  (var mı: {Directory.Exists(legacy)})");
        var oneDriveRedirected = desk.Contains("OneDrive", StringComparison.OrdinalIgnoreCase);
        Console.WriteLine($"OneDrive yönlendirmesi algılandı          : {oneDriveRedirected}");

        var places = new List<(string Name, string Dir)> { ("UserDesktop", desk) };
        if (pub != null) places.Add(("PublicDesktop", pub));
        if (!string.Equals(legacy.TrimEnd('\\'), desk.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && Directory.Exists(legacy))
            places.Add(("LegacyDesktop", legacy));

        var launchers = LauncherDiscovery.Discover();
        var games = launchers.SelectMany(l => l.Games).ToList();

        var items = new List<ScanItem>();
        foreach (var (name, dir) in places)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".lnk" or ".url")) continue;
                items.Add(ext == ".lnk" ? ScanLnk(name, file, games) : ScanUrl(name, file, games));
            }
        }

        Console.WriteLine($"\n=== KISAYOLLAR ({items.Count}) ===");
        foreach (var i in items)
        {
            var plat = i.MatchedPlatform ?? i.UrlPlatformHint ?? i.Company ?? "?";
            var conf = i.MatchConfidence is { } c ? $" {c:0.00}" : "";
            var flag = i.Error != null ? " [OKUNAMADI]" : i.TargetExists == false ? " [KIRIK?]" : (i.Kind == "lnk" && i.Target == null) ? " [HEDEF YOK - paketli uygulama olabilir]" : "";
            Console.WriteLine($"[{i.Location[..3]}] {i.FileName,-40} -> {plat}{conf}{flag}");
        }

        var dup = DuplicateFinder.Find(items.Where(i => i.Target != null)
            .Select(i => new ShortcutIdentity(i.FileName, i.Target, i.Arguments, i.WorkingDir)));
        Console.WriteLine($"\n=== OLASI KOPYALAR ({dup.Count} grup) ===");
        foreach (var g in dup)
            Console.WriteLine("  " + string.Join("  |  ", g.Items.Select(x => x.Path)) + (g.WorkingDirMatches ? "" : "   (çalışma dizini farklı)"));

        Console.WriteLine($"\n=== OYUN PLATFORMLARI ===");
        foreach (var l in launchers)
            Console.WriteLine($"{l.Platform,-16} bulundu: {l.LauncherFound,-5} oyun: {l.Games.Count,3}   {l.Detail}");

        var payload = new { GeneratedUtc = DateTime.UtcNow, OneDriveRedirected = oneDriveRedirected, Places = places.Select(p => p.Name), Items = items, Launchers = launchers.Select(l => new { l.Platform, l.LauncherFound, GameCount = l.Games.Count }), Duplicates = dup.Select(d => d.Items.Select(x => x.Path)) };
        var path = Path.Combine(outDir, "scan-report.json");
        File.WriteAllText(path, red.SerializeAndRedact(payload));
        Console.WriteLine($"\nRapor yazıldı: {path}");
        return 0;
    }

    private static ScanItem ScanLnk(string loc, string file, List<InstalledGame> games)
    {
        try
        {
            var d = ShellLink.Read(file);
            var meta = ExeInfo.Read(d.Target);
            var match = GameMatcher.Match(d.Target, null, games);
            bool? exists = d.Target == null ? null : (File.Exists(d.Target) || Directory.Exists(d.Target));
            return new(loc, Path.GetFileName(file), "lnk", d.Target, d.Arguments, d.WorkingDir, d.IconPath, d.IconIndex, d.HasIdList, exists, null, null,
                meta?.Company, meta?.Product, meta?.Description, meta?.Signer,
                match?.Game.Platform, match?.Game.Name, match?.Evidence, match?.Confidence, null);
        }
        catch (Exception e)
        {
            return new(loc, Path.GetFileName(file), "lnk", null, null, null, null, 0, false, null, null, null, null, null, null, null, null, null, null, null, e.Message);
        }
    }

    private static ScanItem ScanUrl(string loc, string file, List<InstalledGame> games)
    {
        try
        {
            var u = VeyraUI.Core.Shortcuts.UrlFile.Parse(File.ReadAllText(file));
            var match = GameMatcher.Match(null, u.Url, games);
            return new(loc, Path.GetFileName(file), "url", null, null, null, u.IconFile, u.IconIndex, false, null, u.Url, PlatformHints.FromUrl(u.Url),
                null, null, null, null, match?.Game.Platform, match?.Game.Name, match?.Evidence, match?.Confidence, null);
        }
        catch (Exception e)
        {
            return new(loc, Path.GetFileName(file), "url", null, null, null, null, 0, false, null, null, null, null, null, null, null, null, null, null, null, e.Message);
        }
    }
}
