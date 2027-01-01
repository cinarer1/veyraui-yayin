using System.Globalization;
using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Privacy;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

/// <summary>Everything below only READS the desktop and writes to the VeyraUI database. No shortcut is moved, renamed or deleted.</summary>
internal static class ClassifyCommand
{
    private static SqliteStore Open(VeyraUIPaths p) => SqliteStore.Open(p.Database, new SqliteStoreOptions { BackupDirectory = p.DatabaseBackups });

    private static string Lang(string[] args, AppSettings s)
    {
        var l = Commands.Opt(args, "--lang") ?? s.Language;
        if (l is "tr" or "en") return l;
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
    }

    public static int Run(VeyraUIPaths paths, string[] args)
    {
        using var store = Open(paths);
        var settings = new SettingsService(store).Load();
        var lang = Lang(args, settings);
        var noSig = args.Contains("--no-sig");

        var pack = Pipeline.EffectivePack(paths);
        var userRules = Teaching.LoadRules(store);
        var engine = new RecognitionEngine(pack, userRules, lang);

        var installed = new InstalledAppsRegistry().GetInstalledApps();
        var launchers = LauncherSources.Discover(installed);
        var ctx = new ClassificationContext
        {
            Games = LauncherSources.AllGames(launchers),
            Apps = new InstalledAppIndex(installed),
            Exe = new ExeInfoProvider(!noSig),
        };

        var managed = store.Folders.Children(null).Select(f => f.Name).ToList();
        var scan = new ShortcutScanner(new ShellLinkReader()).Scan(DesktopLocations.ForScan(managed));
        new ShortcutSync(store).Apply(scan);
        var results = new ClassificationService(engine, ctx).ClassifyAll(scan.Items);
        var planner = new PlacementPlanner(store, lang == "tr", settings.SuggestDemoFolder);
        var haveFolders = store.Folders.List().Count > 0;

        Console.WriteLine($"Dil: {lang}  |  kurallar: paket {pack.Version} + {userRules.Count} öğretilmiş kural  |  imza kontrolü: {(noSig ? "kapalı" : "açık")}");
        Console.WriteLine("Başlatıcılar:");
        foreach (var l in launchers) Console.WriteLine($"  {l.Platform,-16} {(l.Found ? "bulundu" : "yok    ")}  oyun kaydı: {l.Games.Count,3}   {l.Detail}");

        var rows = results.Select(r => (R: r, P: planner.Suggest(r.Result, r.Shortcut.FileName))).ToList();
        Console.WriteLine($"\n=== SINIFLANDIRMA: {rows.Count} kısayol — Yüksek {rows.Count(x => x.R.Result.Level == ConfidenceLevel.High)}, Orta {rows.Count(x => x.R.Result.Level == ConfidenceLevel.Medium)}, Bilinmeyen {rows.Count(x => x.R.Result.IsUnknown)} ===");
        foreach (var (r, p) in rows.Where(x => !x.R.Result.IsUnknown).OrderBy(x => x.R.Result.Level).ThenBy(x => x.R.Shortcut.FileName))
        {
            var c = r.Result;
            var who = string.Join(" · ", new[] { c.Kind.ToString(), c.PlatformName, c.AppName ?? c.PublisherName }.Where(x => !string.IsNullOrEmpty(x)));
            var where = !haveFolders ? "" : p.FolderPath != null ? $"  → {string.Join("/", p.FolderPath)}{(p.NewSubfolderName != null ? $" (+{p.NewSubfolderName})" : "")}" : $"  → ? ({p.Reason})";
            Console.WriteLine($"[{c.Level.ToString()[0]} {c.Score:0.00}] {r.Shortcut.FileName}  =  {who}{where}");
            if (args.Contains("--why")) foreach (var e in c.Evidence.Take(4)) Console.WriteLine($"        - {e.Code}: {e.Detail} ({e.Weight:0.##})");
        }

        var unknown = rows.Where(x => x.R.Result.IsUnknown).ToList();
        Console.WriteLine($"\n=== BİLİNMEYENLER ({unknown.Count}) — kendiliğinden hiçbir yere konmaz; öğretebilirsin ===");
        foreach (var (r, _) in unknown)
        {
            var hint = r.Result.PlatformName != null ? $"(ipucu: {r.Result.PlatformName})" : "";
            Console.WriteLine($"  {r.Shortcut.FileName}  {hint}  {(r.Shortcut.TargetMissing ? "[hedef yok]" : "")}");
        }

        var groups = SameAppFinder.Find(results);
        Console.WriteLine($"\n=== AYNI UYGULAMAYA AİT OLABİLECEK KISAYOLLAR ({groups.Count}) ===");
        foreach (var g in groups) Console.WriteLine($"  [{g.Strength}] {string.Join("  |  ", g.Items.Select(i => i.Shortcut.FileName))}   ({g.Reason})");

        var dups = DuplicateFinder.Find(scan.Items.Select(i => new ShortcutIdentity(i.FileName, i.Target, i.Arguments, i.WorkingDir)));
        Console.WriteLine($"=== KOPYALAR (aynı hedef + argüman) ({dups.Count}) ===");
        foreach (var d in dups) Console.WriteLine("  " + string.Join("  |  ", d.Items.Select(x => x.Path)));

        var broken = scan.Items.Where(i => i.TargetMissing).ToList();
        Console.WriteLine($"=== HEDEFİ OLMAYAN ({broken.Count}) — hiçbiri silinmez ===");
        foreach (var b in broken) Console.WriteLine($"  {b.FileName}  ->  {b.Target}");

        if (!haveFolders) Console.WriteLine("\nNot: klasör yapın henüz yok. 'veyraui template apply' ve ardından 'veyraui bind-auto' çalıştırınca önerilen klasörler de görünür.");

        var report = Commands.Opt(args, "--report");
        if (report != null)
        {
            var red = Redactor.ForCurrentUser(!args.Contains("--no-redact"));
            var payload = new
            {
                GeneratedUtc = DateTime.UtcNow, PackVersion = pack.Version, Language = lang,
                Items = rows.Select(x => new
                {
                    x.R.Shortcut.FileName, x.R.Shortcut.Location, x.R.Shortcut.Target, x.R.Shortcut.Arguments, x.R.Shortcut.Url,
                    Kind = x.R.Result.Kind.ToString(), Level = x.R.Result.Level.ToString(), x.R.Result.Score,
                    x.R.Result.AppName, x.R.Result.PublisherName, x.R.Result.PlatformName, x.R.Result.CategoryName,
                    Evidence = x.R.Result.Evidence.Select(e => $"{e.Code}: {e.Detail} ({e.Weight:0.##})"),
                    Placement = x.P.FolderPath == null ? null : string.Join("/", x.P.FolderPath), PlacementReason = x.P.Reason,
                }),
                Groups = groups.Select(g => new { g.Strength, g.Reason, Items = g.Items.Select(i => i.Shortcut.FileName) }),
            };
            File.WriteAllText(report, red.SerializeAndRedact(payload));
            Console.WriteLine($"\nRapor yazıldı: {report}  (kullanıcı adı/profil yolu maskelendi)");
        }
        return 0;
    }

    public static int Teach(VeyraUIPaths paths, string[] args)
    {
        using var store = Open(paths);
        if (args.Contains("--list"))
        {
            foreach (var r in Teaching.LoadRules(store))
                Console.WriteLine($"#{r.Id}  {r.Name}  → app={r.AppName ?? "-"} publisher={r.PublisherName ?? "-"} platform={r.PlatformName ?? "-"} category={r.CategoryName ?? "-"} folder={(r.FolderId is { } f ? f.ToString() : "-")}");
            return 0;
        }
        if (Commands.Opt(args, "--remove") is { } rid && long.TryParse(rid, out var id)) { store.UserRules.Delete(id); Console.WriteLine("Kural silindi."); return 0; }

        var fileName = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (fileName == null) { Console.WriteLine("Kullanım: veyraui teach \"Kısayol adı.lnk\" --app X --publisher Y --category Z [--platform P] [--kind game] [--folder \"Oyunlar/Steam\"] [--scope this|exe|folder]"); return 1; }

        var matches = store.Shortcuts.List().Where(s => s.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(s.FileName).Equals(fileName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) { Console.WriteLine("Bu ada sahip kısayol veritabanında yok. Önce 'veyraui scan' çalıştır."); return 1; }
        if (matches.Count > 1) { Console.WriteLine("Birden fazla eşleşme var: " + string.Join(", ", matches.Select(m => m.Path))); return 1; }
        var rec = matches[0];

        long? folderId = null;
        if (Commands.Opt(args, "--folder") is { } fp)
        {
            var node = new FolderService(store).FindByPath(fp.Split('/', StringSplitOptions.RemoveEmptyEntries));
            if (node == null) { Console.WriteLine($"Klasör bulunamadı: {fp}"); return 1; }
            folderId = node.Id;
        }
        var scope = Commands.Opt(args, "--scope") switch { "exe" => TeachScope.SameExecutable, "folder" => TeachScope.SameFolder, _ => TeachScope.ThisShortcut };
        EntryKind? kind = Enum.TryParse<EntryKind>(Commands.Opt(args, "--kind"), true, out var k) ? k : null;
        var facts = new ShortcutFacts(rec.FileName, rec.Kind, rec.Target, rec.Arguments, rec.WorkingDir, rec.IconPath, rec.Url, rec.Fingerprint, null, null, null);
        var rule = Teaching.Teach(store, facts,
            new TeachInput(Commands.Opt(args, "--app"), Commands.Opt(args, "--publisher"), Commands.Opt(args, "--platform"), Commands.Opt(args, "--category"), kind, folderId, scope),
            DateTimeOffset.UtcNow);
        Console.WriteLine($"Öğretildi (kural #{rule.Id}, kapsam: {scope}). Tekrar 'veyraui classify' çalıştırınca uygulanır.");
        return 0;
    }

    public static int BindAuto(VeyraUIPaths paths)
    {
        using var store = Open(paths);
        var n = PlacementPlanner.AutoBind(store, RulePackLoader.LoadBuiltin(), DateTimeOffset.UtcNow);
        Console.WriteLine($"{n} yeni klasör bağlantısı oluşturuldu.");
        foreach (var b in store.FolderBindings.List())
            Console.WriteLine($"  {b.EntityKind,-9} {b.EntityKey,-22} → klasör #{b.FolderId} ({string.Join("/", new FolderService(store).GetSegments(b.FolderId))})");
        return 0;
    }

    public static int Sig(string[] args)
    {
        var path = args.Skip(1).FirstOrDefault();
        if (path == null || !File.Exists(path)) { Console.WriteLine("Kullanım: veyraui sig \"C:\\yol\\program.exe\""); return 1; }
        var info = new ExeInfoProvider().Read(path);
        Console.WriteLine($"Yayıncı (dosya bilgisi): {info?.Company ?? "-"}");
        Console.WriteLine($"Ürün                   : {info?.Product ?? "-"}");
        Console.WriteLine($"İmzalayan              : {info?.Signer ?? "-"}");
        Console.WriteLine($"İmza geçerli mi        : {(info?.SignatureValid is { } v ? (v ? "evet" : "HAYIR (imza var ama güvenilir değil)") : "bilinmiyor (gömülü imza yok)")}");
        return 0;
    }

    public static int Pack(string[] args)
    {
        var sub = args.Skip(1).FirstOrDefault() ?? "info";
        if (sub == "validate")
        {
            var file = args.Skip(2).FirstOrDefault();
            if (file == null) { Console.WriteLine("Kullanım: veyraui pack validate dosya.json"); return 1; }
            try { var p = RulePackLoader.LoadValidated(File.ReadAllText(file)); Console.WriteLine($"Geçerli: {p.PackId} {p.Version} — {p.Publishers.Count} yayıncı, {p.Platforms.Count} platform, {p.Apps.Count} uygulama."); return 0; }
            catch (PackException e) { Console.WriteLine("GEÇERSİZ:"); foreach (var m in e.Errors) Console.WriteLine("  - " + m); return 1; }
        }
        var b = RulePackLoader.LoadBuiltin();
        Console.WriteLine($"Gömülü paket {b.PackId} {b.Version}: {b.Publishers.Count} yayıncı, {b.Platforms.Count} platform, {b.Categories.Count} kategori, {b.Apps.Count} uygulama, {b.Apps.Sum(a => a.Rules.Count)} kural");
        return 0;
    }
}
