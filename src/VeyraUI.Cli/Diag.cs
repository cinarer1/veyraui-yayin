using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Model;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Privacy;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

/// <summary>
/// "veyraui diag": one safe, read-mostly command that checks everything which can only be checked on a real Windows PC
/// and packs the answers into a single zip the user can send back. Nothing on the desktop is changed
/// (the only writes are a throw-away folder in %TEMP% and the VeyraUI database).
/// </summary>
internal static class Diag
{
    private static object Safe(Func<object?> f)
    {
        try { return f() ?? "null"; }
        catch (Exception e) { return new { error = e.GetType().Name, message = e.Message }; }
    }

    public static int Run(VeyraUIPaths paths, string[] args)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var outDir = Commands.Opt(args, "--out") ?? Environment.CurrentDirectory;
        var work = Path.Combine(Path.GetTempPath(), "veyraui-diag-" + stamp);
        Directory.CreateDirectory(Path.Combine(work, "icons"));
        Console.WriteLine("Tanılama çalışıyor (masaüstüne hiçbir şey yazılmaz)...");

        var report = new Dictionary<string, object?>
        {
            ["generatedUtc"] = DateTime.UtcNow, ["appVersion"] = typeof(Diag).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            ["system"] = Safe(SystemInfo.Describe),
        };

        using var store = Pipeline.OpenStore(paths);
        PipelineResult? p = null;
        report["scanAndClassify"] = Safe(() => { p = Pipeline.Run(store, paths, args); return Summary(p); });
        if (p != null)
        {
            var pr = p;
            Console.WriteLine("  Epic klasörleri inceleniyor...");     report["epic"] = Safe(() => EpicProbe(pr));
            Console.WriteLine("  İmzalar kontrol ediliyor...");        report["signatures"] = Safe(() => SignatureProbe(pr));
            Console.WriteLine("  Simgeler çıkarılıyor...");            report["iconExtraction"] = Safe(() => IconProbe(pr, work));
            Console.WriteLine("  Plan önizlemesi hazırlanıyor...");    report["planPreview"] = Safe(() => PlanSummary(store, pr, args));
        }
        Console.WriteLine("  Klasör simgesi deneyi (geçici klasörde)...");
        report["folderIconRoundTrip"] = Safe(() => FolderIconTest(work));
        report["database"] = Safe(() => new
        {
            paths.Root, SchemaVersion = store.SchemaVersion, Folders = store.Folders.List().Count, Shortcuts = store.Shortcuts.List().Count,
            UserRules = store.UserRules.List().Count, Bindings = store.FolderBindings.List().Count,
            JournalBatches = new SafeMover(paths.Journal).ListBatches().Count, ShortcutBackups = new BackupService(paths.ShortcutBackups).List().Count,
        });

        var red = Redactor.ForCurrentUser(!args.Contains("--no-redact"));
        string json;
        try { json = red.SerializeAndRedact(report); }
        catch (InvalidOperationException e) { json = JsonSerializer.Serialize(new { error = e.Message }); }
        File.WriteAllText(Path.Combine(work, "diag.json"), json);

        var zip = Path.Combine(outDir, $"veyraui-diag-{stamp}.zip");
        ZipFile.CreateFromDirectory(work, zip);
        try { Directory.Delete(work, true); } catch (IOException) { }
        Console.WriteLine($"\nHazır: {zip}");
        Console.WriteLine("Bu zip'i bana gönder. İçinde kullanıcı adın maskelenmiş bir JSON ve uygulama simgesi görselleri var; kişisel dosya yok.");
        return 0;
    }

    private static object Summary(PipelineResult p)
    {
        var results = p.Results;
        return new
        {
            Language = p.Lang, PackVersion = p.Pack.Version, InstalledAppRecords = p.Installed.Count,
            Locations = p.Scan.ScannedLocations, UnavailableLocations = p.Scan.UnavailableLocations,
            Shortcuts = results.Count, ByLocation = results.GroupBy(r => r.Shortcut.Location).ToDictionary(g => g.Key, g => g.Count()),
            Levels = results.GroupBy(r => r.Result.Level.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            Kinds = results.GroupBy(r => r.Result.Kind.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            Unknown = results.Where(r => r.Result.IsUnknown).Select(r => new { r.Shortcut.FileName, Hint = r.Result.PlatformName ?? r.Result.PublisherName, r.Shortcut.TargetMissing }),
            MediumConfidence = results.Where(r => r.Result.Level == ConfidenceLevel.Medium).Select(r => new { r.Shortcut.FileName, r.Result.Score, r.Result.AppName, r.Result.PublisherName, r.Result.PlatformName }),
            SameAppGroups = SameAppFinder.Find(results).Select(g => new { g.Strength, g.Reason, Files = g.Items.Select(i => i.Shortcut.FileName) }),
            BrokenTargets = results.Where(r => r.Shortcut.TargetMissing).Select(r => r.Shortcut.FileName),
            Launchers = p.Launchers.Select(l => new { l.Platform, l.Found, l.Detail, Games = l.Games.Count }),
        };
    }

    // ---- Epic: the ".egstore" assumption, checked against reality (names/types only, never file contents) ----
    private static IEnumerable<string> Ancestors(string? path, int levels)
    {
        var cur = path;
        for (var i = 0; i < levels && !string.IsNullOrEmpty(cur); i++)
        {
            cur = Path.GetDirectoryName(cur);
            if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur) && cur.Length > 3) yield return cur;
        }
    }

    private static object EpicProbe(PipelineResult p)
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in p.Results.Where(r => r.Result.PlatformName == "Epic Games" || (r.Shortcut.Url?.StartsWith("com.epicgames", StringComparison.OrdinalIgnoreCase) ?? false)))
            foreach (var d in Ancestors(r.Shortcut.Target, 4).Concat(Ancestors(r.Shortcut.IconPath, 4))) dirs.Add(d);

        object Probe(string dir)
        {
            var eg = Path.Combine(dir, ".egstore");
            var exists = Directory.Exists(eg);
            object? keys = null;
            if (exists)
            {
                var first = Directory.EnumerateFiles(eg, "*.mancpn").FirstOrDefault();
                if (first != null)
                    try { using var doc = JsonDocument.Parse(File.ReadAllText(first)); keys = doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ValueKind.ToString()) : doc.RootElement.ValueKind.ToString(); }
                    catch (Exception e) when (e is JsonException or IOException) { keys = "unreadable: " + e.GetType().Name; }
            }
            return new
            {
                Folder = dir, EgstoreExists = exists,
                EgstoreFiles = exists ? Directory.EnumerateFileSystemEntries(eg).Take(20).Select(f => new { Name = Path.GetFileName(f), Size = File.Exists(f) ? new FileInfo(f).Length : -1 }) : null,
                MancpnTopLevelKeys = keys, ParsedByVeyraUI = EpicLocator.TryReadEgStore(dir)?.Id,
            };
        }

        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var epicData = Path.Combine(common, "Epic");
        object? listing = null;
        if (Directory.Exists(epicData))
            listing = Directory.EnumerateFileSystemEntries(epicData, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Take(120).Select(f => Path.GetRelativePath(epicData, f));
        var dat = Path.Combine(epicData, "UnrealEngineLauncher", "LauncherInstalled.dat");
        return new
        {
            CandidateFolders = dirs.Take(12).Select(Probe),
            ProgramDataEpicExists = Directory.Exists(epicData), ProgramDataEpicListing = listing,
            ManifestsFolderExists = Directory.Exists(Path.Combine(epicData, "EpicGamesLauncher", "Data", "Manifests")),
            LauncherInstalledDat = File.Exists(dat) ? new { Exists = true, ParsedGames = TryCount(dat) } : new { Exists = false, ParsedGames = 0 },
        };
    }

    private static int TryCount(string dat) { try { return EpicLocator.ParseLauncherInstalled(File.ReadAllText(dat)).Count; } catch (Exception e) when (e is IOException or JsonException) { return -1; } }

    // ---- signatures ----
    private static object SignatureProbe(PipelineResult p)
    {
        var exes = new List<string>();
        foreach (var c in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Google\Chrome\Application\chrome.exe",
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + @"\Microsoft\Edge\Application\msedge.exe",
            Path.Combine(Environment.SystemDirectory, "notepad.exe"),
        }) if (File.Exists(c)) exes.Add(c);
        exes.AddRange(p.Results.Select(r => r.Shortcut.Target).Where(t => t != null && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(t)).Select(t => t!).Distinct(StringComparer.OrdinalIgnoreCase).Take(10));
        var provider = new ExeInfoProvider(true);
        return exes.Distinct(StringComparer.OrdinalIgnoreCase).Select(e =>
        {
            var i = provider.Read(e);
            return new { File = Path.GetFileName(e), i?.Company, i?.Product, i?.Signer, SignatureValid = i?.SignatureValid?.ToString() ?? "no embedded signature" };
        });
    }

    // ---- real icon extraction + folder-icon rendering ----
    private static object IconProbe(PipelineResult p, string work)
    {
        var sources = new List<(string Path, int Index, string Shortcut)>();
        foreach (var r in p.Results)
        {
            var s = r.Shortcut;
            var src = !string.IsNullOrEmpty(s.IconPath) && File.Exists(s.IconPath) ? (s.IconPath, s.IconIndex) : (s.Target, 0);
            if (src.Item1 != null && File.Exists(src.Item1) && sources.All(x => !x.Path.Equals(src.Item1, StringComparison.OrdinalIgnoreCase))) sources.Add((src.Item1, src.Item2, s.FileName));
            if (sources.Count >= 6) break;
        }
        var n = 0; var list = new List<object>();
        foreach (var (path, idx, name) in sources)
        {
            var img = IconExtractor.Extract(path, idx);
            if (img == null) { list.Add(new { Shortcut = name, Source = Path.GetFileName(path), Extracted = false }); continue; }
            n++;
            File.WriteAllBytes(Path.Combine(work, "icons", $"{n:D2}-source.png"), ImageOps.ToPng(img));
            File.WriteAllBytes(Path.Combine(work, "icons", $"{n:D2}-folder-badge.png"), ImageOps.ToPng(FolderIconRenderer.Render(img, FolderIconStyle.BadgeOnFolder)));
            list.Add(new { Shortcut = name, Source = Path.GetFileName(path), Extracted = true, img.Width, img.Height, OpaqueShare = Math.Round(img.OpaqueShare(), 2), Files = $"icons/{n:D2}-source.png, icons/{n:D2}-folder-badge.png" });
        }
        return list;
    }

    private static object PlanSummary(VeyraUI.Storage.Sqlite.SqliteStore store, PipelineResult p, string[] args)
    {
        if (store.Folders.List().Count == 0) return new { Note = "no folder tree yet (run: veyraui template apply, then veyraui bind-auto)" };
        var planner = new PlacementPlanner(store, p.Lang == "tr", p.Settings.SuggestDemoFolder);
        var plan = PlanBuilder.Build(store, p.Desktop, p.Results, planner, new PlanOptions(ConfidenceLevel.High, true, p.Lang));
        return new
        {
            plan.PlanId, Moves = plan.Moves.Count, Groups = plan.Groups.Select(g => new { g.Label, Dest = string.Join("/", g.DestPath), g.Count }),
            FoldersToCreate = plan.FoldersToCreate.Select(f => string.Join("/", f)),
            Skipped = plan.Skipped.GroupBy(s => s.Reason.ToString()).ToDictionary(g => g.Key, g => g.Count()),
        };
    }

    // ---- folder icon, end to end, in a throw-away folder ----
    private static object FolderIconTest(string work)
    {
        var root = Path.Combine(Path.GetTempPath(), "veyraui-icontest-" + Guid.NewGuid().ToString("N")[..8]);
        var folder = Path.Combine(root, "TestFolder"); Directory.CreateDirectory(folder);
        try
        {
            var ini = Path.Combine(folder, "desktop.ini");
            File.WriteAllBytes(ini, DesktopIni.Parse(System.Text.Encoding.UTF8.GetBytes("[.ShellClassInfo]\r\nLocalizedResourceName=VeyraUI Test\r\n")).ToBytes());   // a pre-existing ini that must survive

            var logo = ImageLoader.Load(TestIcon.RenderPngBytes());
            var ico = FolderIconRenderer.BuildIco(logo, FolderIconStyle.BadgeOnFolder);
            var svc = new FolderIconService(new ShellNotifier());
            var iconName = svc.Apply(folder, ico);
            var after = svc.Inspect(folder);
            var iniAfter = DesktopIni.Parse(File.ReadAllBytes(ini));
            var iconPath = Path.Combine(folder, iconName);
            var decoded = IcoDecoder.DecodeLargest(File.ReadAllBytes(iconPath));
            var result = new Dictionary<string, object?>
            {
                ["iconFileName"] = iconName,
                ["iconResourceIsRelative"] = after.IniIconResource is { } r && !r.Contains('\\') && !r.Contains(':'),
                ["iniKeepsExistingKey"] = iniAfter.Get(".ShellClassInfo", "LocalizedResourceName") == "VeyraUI Test",
                ["iconFileAttributes"] = File.GetAttributes(iconPath).ToString(),
                ["iniAttributes"] = File.GetAttributes(ini).ToString(),
                ["folderAttributes"] = File.GetAttributes(folder).ToString(),
                ["icoDecodesTo"] = $"{decoded.Width}x{decoded.Height}",
            };
            svc.Remove(folder);
            result["afterRemove_iconFileGone"] = !File.Exists(iconPath);
            result["afterRemove_existingKeyStillThere"] = File.Exists(ini) && DesktopIni.Parse(File.ReadAllBytes(ini)).Get(".ShellClassInfo", "LocalizedResourceName") == "VeyraUI Test";
            return result;
        }
        finally { try { SafeDelete.Tree(root); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}
