using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Model;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

internal static class Commands
{
    public static string? Opt(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static int Help()
    {
        Console.WriteLine("""
            veyraui - Aşama 1 doğrulama aracı

              veyraui selftest [--keep]   Gerçek COM + gerçek SQLite + gerçek dosya sistemiyle, geçici bir sahte masaüstünde
                                          uçtan uca test (tarama, eşitleme, taşıma, yedek, geri alma). Masaüstüne DOKUNMAZ.
              veyraui scan                Gerçek masaüstünü + ortak masaüstünü tarar, VeyraUI veritabanına işler (kısayollara dokunmaz).
              veyraui status              Veritabanı, işlem günlüğü ve yedek özeti.
              veyraui template preview|apply [--en]
                                          Örnek klasör yapısını gösterir / veritabanına ekler (masaüstünde klasör OLUŞTURMAZ).

              veyraui classify [--why] [--lang tr|en] [--no-sig] [--report dosya.json]
                                          Masaüstünü sınıflandırır; her kısayol için tür/platform/uygulama, güven puanı ve (klasör
                                          yapın varsa) önerilen klasörü gösterir. HİÇBİR ŞEYİ TAŞIMAZ.
              veyraui template apply  →  veyraui bind-auto
                                          Klasörleri Steam/Adobe/Tasarım gibi platform, yayıncı ve kategorilere bağlar.
              veyraui teach "Ad.lnk" --app X --publisher Y --category Z [--folder "Oyunlar/Steam"] [--scope this|exe|folder]
              veyraui teach --list | --remove <no>
                                          Tanınmayan bir kısayolu öğretir; kalıcı saklanır.
              veyraui sig "C:\yol\program.exe"   EXE'nin yayıncı/imza bilgisini gösterir.
              veyraui pack [info]|validate dosya.json   Kural paketini gösterir / doğrular.

              veyraui diag                Tek komutla tanılama paketi (zip) üretir: sistem, Epic, imza, simge çıkarma, klasör simgesi
                                          deneyi, plan önizlemesi. Masaüstüne dokunmaz. Zip'i bana gönder.
              veyraui plan [--min-level medium] [--no-subfolders]
                                          Ne taşınacağını ÖNİZLER (taşımaz), plan numarası verir.
              veyraui apply --plan <no> [--yes]   Önizlenen planı (onayla) uygular; önce yedek alır.
              veyraui undo [no|last]  |  veyraui history
              veyraui folders list | materialize | add "Programlar/Ofis" | rename "yol" "yeni ad" | delete "yol"
                                          Klasör ağacını gösterir/düzenler; masaüstünde boş klasörler oluşturur.
              veyraui bind list | set launchers "Oyunlar/Başlatıcılar" | set category "Ofis" "Programlar/Ofis" | remove <no>
                                          Hangi şeyin hangi klasöre gideceğini seç (başlatıcılar, kategori, yayıncı, platform, uygulama).
              veyraui backup create|list|restore <no>|prune --keep N
              veyraui icon set|from-exe|from-shortcut|remove|repair|inspect|auto|preview|extract
                                          Klasör simgeleri: logo yükle, EXE'den çıkar, onar, önizle.

            Ortak seçenek: --data <klasör>  (varsayılan: %LOCALAPPDATA%\VeyraUI\Data)
            """);
        return 0;
    }

    private static SqliteStore Open(VeyraUIPaths p) => SqliteStore.Open(p.Database, new SqliteStoreOptions { BackupDirectory = p.DatabaseBackups });

    public static int Scan(VeyraUIPaths paths)
    {
        using var store = Open(paths);
        var managed = store.Folders.Children(null).Select(f => f.Name).ToList();
        var scan = new ShortcutScanner(new ShellLinkReader()).Scan(DesktopLocations.ForScan(managed));
        var sum = new ShortcutSync(store).Apply(scan);

        Console.WriteLine($"Kullanıcı masaüstü : {DesktopLocations.UserDesktop()}");
        Console.WriteLine($"Ortak masaüstü     : {DesktopLocations.SharedDesktop()}");
        Console.WriteLine($"Taranan konumlar   : {string.Join(", ", scan.ScannedLocations)}");
        if (scan.UnavailableLocations.Count > 0) Console.WriteLine($"Okunamayan konumlar: {string.Join(", ", scan.UnavailableLocations)}");
        foreach (var g in scan.Items.GroupBy(i => i.Location)) Console.WriteLine($"  {g.Key,-14} {g.Count(),3} kısayol");

        Console.WriteLine($"\nEşitleme: yeni {sum.Added}, güncellenen {sum.Updated}, değişmeyen {sum.Unchanged}, kayıp {sum.MarkedMissing}, taşınmış-bulunan {sum.Relocated}, geri gelen {sum.Reappeared}");

        var broken = scan.Items.Where(i => i.TargetMissing).ToList();
        var noTarget = scan.Items.Where(i => i.NoTarget).ToList();
        Console.WriteLine($"\nKırık olabilecek (hedef yok): {broken.Count}");
        foreach (var b in broken) Console.WriteLine($"  - {b.FileName}  ->  {b.Target}");
        Console.WriteLine($"Hedefi okunamayan (paketli uygulama olabilir): {noTarget.Count}");
        foreach (var b in noTarget) Console.WriteLine($"  - {b.FileName}");

        var dups = DuplicateFinder.Find(scan.Items.Select(i => new ShortcutIdentity(i.FileName, i.Target, i.Arguments, i.WorkingDir)));
        Console.WriteLine($"Olası kopya grupları: {dups.Count}");
        foreach (var d in dups) Console.WriteLine("  - " + string.Join("  |  ", d.Items.Select(x => x.Path)));

        if (scan.Problems.Count > 0)
        {
            Console.WriteLine($"\nOkunamayan dosyalar: {scan.Problems.Count}");
            foreach (var p in scan.Problems.Take(10)) Console.WriteLine($"  - {p.Path}: {p.Message}");
        }
        Console.WriteLine($"\nVeritabanı: {paths.Database}");
        return 0;
    }

    public static int Status(VeyraUIPaths paths)
    {
        using var store = Open(paths);
        var all = store.Shortcuts.List();
        var s = new SettingsService(store).Load();
        Console.WriteLine($"Veri klasörü      : {paths.Root}");
        Console.WriteLine($"Şema sürümü       : {store.SchemaVersion}");
        Console.WriteLine($"Klasör düğümleri  : {store.Folders.List().Count}");
        Console.WriteLine($"Kısayollar        : {all.Count(x => x.Status == ShortcutStatus.Present)} mevcut, {all.Count(x => x.Status == ShortcutStatus.Missing)} kayıp");
        Console.WriteLine($"Yayıncı/Platform/Kategori/Uygulama: {store.Publishers.List().Count}/{store.Platforms.List().Count}/{store.Categories.List().Count}/{store.Apps.List().Count}");
        var batches = new SafeMover(paths.Journal).ListBatches();
        Console.WriteLine($"İşlem günlüğü     : {batches.Count} toplu işlem ({batches.Count(b => !b.Completed)} yarım)");
        Console.WriteLine($"Kısayol yedekleri : {new BackupService(paths.ShortcutBackups).List().Count}");
        Console.WriteLine($"Veritabanı yedekleri: {(Directory.Exists(paths.DatabaseBackups) ? Directory.GetFiles(paths.DatabaseBackups).Length : 0)}");
        Console.WriteLine($"Ayarlar           : tema={s.Theme}, dil={s.Language}");
        return 0;
    }

    public static int Template(VeyraUIPaths paths, string[] args)
    {
        using var store = Open(paths);
        var svc = new FolderService(store);
        var t = FolderTemplates.Default(turkish: !args.Contains("--en"));
        var sub = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"))?.ToLowerInvariant() ?? "preview";
        if (sub == "apply")
        {
            var r = svc.ApplyTemplate(t);
            Console.WriteLine($"Oluşturulan: {r.Created}, zaten var olan: {r.AlreadyExisting}  (yalnızca veritabanı; masaüstünde klasör oluşturulmadı)");
            return 0;
        }
        foreach (var i in svc.PreviewTemplate(t)) Console.WriteLine($"{(i.Exists ? "var  " : "yeni ")} {i.Path}");
        return 0;
    }
}
