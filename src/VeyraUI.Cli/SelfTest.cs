using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

/// <summary>
/// End-to-end test of everything that cannot run on a non-Windows machine: real COM shortcuts, the real
/// Microsoft.Data.Sqlite package with a file database, and real NTFS moves. Works only inside a temp folder.
/// </summary>
internal static class SelfTest
{
    private static int _fail, _total;

    private static void Check(string name, bool ok, string? detail = null)
    {
        _total++;
        if (!ok) _fail++;
        Console.WriteLine($"  {(ok ? "GEÇTİ " : "KALDI ")} {name}{(!ok && detail != null ? "  -> " + detail : "")}");
    }

    public static int Run(bool keep)
    {
        var root = Path.Combine(Path.GetTempPath(), "VeyraUISelfTest-" + Guid.NewGuid().ToString("N")[..8]);
        var desktop = Path.Combine(root, "Desktop");
        var paths = new VeyraUIPaths(Path.Combine(root, "Data")).EnsureCreated();
        Directory.CreateDirectory(desktop);
        Console.WriteLine($"Sahte masaüstü: {desktop}\n");

        try
        {
            var sys = Environment.SystemDirectory;
            var notepad = Path.Combine(sys, "notepad.exe");
            var cmdExe = Path.Combine(sys, "cmd.exe");
            const string args1 = "\"C:\\Test Klasör\\a b.txt\" --bayrak=1";
            var iconPath = Path.Combine(sys, "shell32.dll");

            var lnkNotes = Path.Combine(desktop, "Çalışma Notları.lnk");
            var lnkNotes2 = Path.Combine(desktop, "Çalışma Notları (kopya).lnk");
            var lnkCmd = Path.Combine(desktop, "Komut İstemi.lnk");
            var lnkCmd2 = Path.Combine(desktop, "Komut İstemi (başka).lnk");
            var lnkBroken = Path.Combine(desktop, "Kırık.lnk");
            ShellLinkWriter.Create(lnkNotes, notepad, args1, sys, iconPath, 3, "VeyraUI self-test");
            ShellLinkWriter.Create(lnkNotes2, notepad, args1, sys, iconPath, 3, null);
            ShellLinkWriter.Create(lnkCmd, cmdExe, "/k echo test", sys, null, 0, null);
            ShellLinkWriter.Create(lnkCmd2, cmdExe, "/c echo other", sys, null, 0, null);
            ShellLinkWriter.Create(lnkBroken, Path.Combine(root, "yok", "x.exe"), null, null, null, 0, null);
            File.WriteAllText(Path.Combine(desktop, "Steam Oyunu.url"), "[InternetShortcut]\r\nURL=steam://rungameid/730\r\nIconIndex=0\r\n");

            var reader = new ShellLinkReader();
            var scanner = new ShortcutScanner(reader);

            Console.WriteLine("1) Gerçek COM ile tarama");
            var scan = scanner.Scan([new ScanLocation(ShortcutLocations.UserDesktop, desktop)]);
            Check("6 kısayol bulundu, sorun yok", scan.Items.Count == 6 && scan.Problems.Count == 0, $"{scan.Items.Count} öğe, {scan.Problems.Count} sorun");
            var notes = scan.Items.FirstOrDefault(i => i.FileName == "Çalışma Notları.lnk");
            Check("hedef okundu", notes != null && string.Equals(notes.Target, notepad, StringComparison.OrdinalIgnoreCase), notes?.Target);
            Check("argümanlar (boşluk/Türkçe karakter) birebir", notes?.Arguments == args1, notes?.Arguments);
            Check("çalışma dizini okundu", string.Equals(notes?.WorkingDir, sys, StringComparison.OrdinalIgnoreCase), notes?.WorkingDir);
            Check("simge yolu ve sırası okundu", notes != null && string.Equals(notes.IconPath, iconPath, StringComparison.OrdinalIgnoreCase) && notes.IconIndex == 3, $"{notes?.IconPath},{notes?.IconIndex}");
            Check("kırık kısayol tam 1 tane işaretlendi", scan.Items.Count(i => i.TargetMissing) == 1 && scan.Items.Single(i => i.TargetMissing).FileName == "Kırık.lnk");
            var dups = DuplicateFinder.Find(scan.Items.Select(i => new ShortcutIdentity(i.FileName, i.Target, i.Arguments, i.WorkingDir)));
            Check("kopya: yalnızca aynı hedef+argümanlı çift; farklı argümanlı cmd.exe'ler kopya sayılmadı",
                dups.Count == 1 && dups[0].Items.Count == 2 && dups[0].Items.All(x => x.Path.StartsWith("Çalışma Notları")));

            Console.WriteLine("2) Gerçek SQLite dosyası + eşitleme");
            var opts = new SqliteStoreOptions { BackupDirectory = paths.DatabaseBackups };
            var store = SqliteStore.Open(paths.Database, opts);
            var sync = new ShortcutSync(store);
            Check("ilk eşitleme 6 kayıt ekledi", sync.Apply(scan).Added == 6);
            Check("ikinci eşitleme değişiklik yapmadı", sync.Apply(scanner.Scan([new ScanLocation(ShortcutLocations.UserDesktop, desktop)])) is { Added: 0, Updated: 0, Unchanged: 6 });

            Console.WriteLine("3) Klasör yapısı");
            var folders = new FolderService(store);
            var tplCount = FolderTemplates.Default(true).NodeCount;
            Check($"Türkçe örnek yapı: {tplCount} klasör", folders.ApplyTemplate(FolderTemplates.Default(true)).Created == tplCount);
            var steam = store.Folders.List().Single(f => f.Name == "Steam");
            var ms = store.Folders.List().Single(f => f.Name == "Microsoft");

            Console.WriteLine("4) Güvenli taşıma");
            var hashNotes = SafeMover.HashFile(lnkNotes);
            var comBefore = reader.ReadLnk(lnkNotes);
            var journal = new SafeMover(paths.Journal);
            var backup = new BackupService(paths.ShortcutBackups);
            var mover = new ShortcutMover(store, journal, backup, desktop);
            ShortcutRecord Rec(string n) => store.Shortcuts.List().Single(r => r.FileName == n);
            var outcome = mover.Move([new(Rec("Çalışma Notları.lnk").Id, steam.Id), new(Rec("Komut İstemi.lnk").Id, ms.Id)], "selftest");
            Check("2 dosya taşındı, hata yok", outcome is { Moved: 2, Failed: 0 }, string.Join("; ", outcome.Messages));
            var movedNotes = Path.Combine(desktop, "Oyunlar", "Steam", "Çalışma Notları.lnk");
            Check("dosya beklenen klasörde, eskisi yok", File.Exists(movedNotes) && !File.Exists(lnkNotes));
            Check("taşınan .lnk bayt bayt aynı", File.Exists(movedNotes) && SafeMover.HashFile(movedNotes) == hashNotes);
            Check("COM ile okunan tüm alanlar taşımadan sonra da aynı", File.Exists(movedNotes) && reader.ReadLnk(movedNotes) == comBefore);
            Check("yedek anlık görüntüsü 2 dosya içeriyor", backup.Load(outcome.BackupId!)?.Entries.Count == 2);
            var rescan = sync.Apply(scanner.Scan(Locations(store, desktop)));
            Check("tarama sonrası veritabanı ile disk uyumlu (yeni/kayıp/taşınmış yok)", rescan is { Added: 0, MarkedMissing: 0, Relocated: 0 }, rescan.ToString());

            Console.WriteLine("5) Çakışma");
            var clash = Path.Combine(desktop, "Oyunlar", "Steam", "Çalışma Notları (kopya).lnk");
            ShellLinkWriter.Create(clash, cmdExe, "bu dosya zaten orada", null, null, 0, null);
            var clashHash = SafeMover.HashFile(clash);
            var o2 = mover.Move([new(Rec("Çalışma Notları (kopya).lnk").Id, steam.Id)], "selftest-clash");
            Check("çakışan hedef reddedildi", o2 is { Moved: 0, Failed: 1 });
            Check("hedefteki dosyaya dokunulmadı", SafeMover.HashFile(clash) == clashHash);
            File.Delete(clash);

            Console.WriteLine("6) Veritabanı yeniden açılınca");
            store.Dispose();
            using (var again = SqliteStore.Open(paths.Database, opts))
            {
                Check("kısayollar ve klasörler kalıcı", again.Shortcuts.List().Count == 6 && again.Folders.List().Count == tplCount);
                Check("taşınan kayıt yeni yolu hatırlıyor", again.Shortcuts.List().Single(r => r.FileName == "Çalışma Notları.lnk").Path.Equals(movedNotes, StringComparison.OrdinalIgnoreCase));
                new SettingsService(again).Save(new AppSettings { Theme = ThemeMode.Dark, Language = "tr" });
                Check("ayarlar kalıcı", new SettingsService(again).Load() is { Theme: ThemeMode.Dark, Language: "tr" });
                store = again;

                Console.WriteLine("7) Geri alma");
                var mover2 = new ShortcutMover(again, journal, backup, desktop);
                mover2.Undo(outcome.BatchId);
                Check("dosyalar eski yerinde", File.Exists(lnkNotes) && File.Exists(lnkCmd));
                Check("içerik hâlâ aynı", SafeMover.HashFile(lnkNotes) == hashNotes);
                Check("oluşturulan klasörler temizlendi", !Directory.Exists(Path.Combine(desktop, "Oyunlar")) && !Directory.Exists(Path.Combine(desktop, "Programlar")));
                Check("veritabanı eski yolu geri aldı", again.Shortcuts.List().Single(r => r.FileName == "Çalışma Notları.lnk").Path.Equals(lnkNotes, StringComparison.OrdinalIgnoreCase));
                Check("işlem günlüğünde 2 toplu işlem kayıtlı", journal.ListBatches().Count == 2);

                Console.WriteLine("8) Tanıma, yerleştirme ve öğretme (gerçek EXE bilgisi + gerçek kurulu uygulama kayıtları)");
                var pack = RulePackLoader.LoadBuiltin();
                Check($"gömülü kural paketi yüklendi ({pack.Apps.Count} uygulama)", pack.Apps.Count > 100);
                Check("klasörler platform/yayıncı/kategoriye bağlandı", PlacementPlanner.AutoBind(again, pack, DateTimeOffset.UtcNow) >= 14);
                var installed = new InstalledAppsRegistry().GetInstalledApps();
                Check($"kurulu uygulama kayıtları okundu ({installed.Count})", installed.Count > 0);
                var ctx = new ClassificationContext { Apps = new InstalledAppIndex(installed), Exe = new ExeInfoProvider(true), EgStore = _ => null };
                var nowScan = scanner.Scan([new ScanLocation(ShortcutLocations.UserDesktop, desktop)]);
                ClassificationService Svc() => new(new RecognitionEngine(pack, Teaching.LoadRules(again), "tr"), ctx);
                var byName = Svc().ClassifyAll(nowScan.Items).ToDictionary(c => c.Shortcut.FileName);
                Check("notepad.exe → Notepad", byName["Çalışma Notları.lnk"].Result.AppName == "Notepad", byName["Çalışma Notları.lnk"].Result.AppName);
                Check("steam:// adresi → Steam oyunu", byName["Steam Oyunu.url"].Result is { Kind: EntryKind.Game, PlatformName: "Steam" });
                Check("cmd.exe → yayıncı Microsoft (EXE dosya bilgisinden)", byName["Komut İstemi.lnk"].Result.PublisherName == "Microsoft", byName["Komut İstemi.lnk"].Result.PublisherName);
                Check("hedefi olmayan kısayol bilinmeyen kalır", byName["Kırık.lnk"].Result.IsUnknown);
                var place = new PlacementPlanner(again, true, true).Suggest(byName["Steam Oyunu.url"].Result, "Steam Oyunu.url");
                Check("Steam oyunu için önerilen klasör Oyunlar/Steam", place.FolderPath is { } fp && string.Join("/", fp) == "Oyunlar/Steam", place.Reason);
                var broken = byName["Kırık.lnk"];
                Teaching.Teach(again, broken.Facts, new TeachInput("Test Uygulama", "Test Yayıncı", null, "Yardımcı araçlar", null, null), DateTimeOffset.UtcNow);
                var learned = Svc().Classify(broken.Shortcut).Result;
                Check("öğretilen kural uygulanıyor (yüksek güven)", learned is { AppName: "Test Uygulama", Level: ConfidenceLevel.High });
                var info = new ExeInfoProvider(true).Read(notepad);
                Console.WriteLine($"  (bilgi) notepad.exe → yayıncı={info?.Company ?? "-"}, imzalayan={info?.Signer ?? "-"}, imza={(info?.SignatureValid is { } v ? (v ? "geçerli" : "GEÇERSİZ") : "bilinmiyor")}");

                Console.WriteLine("9) Plan, gerçek klasörler ve klasör simgesi (gerçek NTFS)");
                var winOnly = OperatingSystem.IsWindows();   // file attributes Hidden/System/ReadOnly are only meaningful on Windows
                var planNow = PlanBuilder.Build(again, desktop, Svc().ClassifyAll(scanner.Scan([new ScanLocation(ShortcutLocations.UserDesktop, desktop)]).Items),
                    new PlacementPlanner(again, true, true), new PlanOptions());
                Check("plan: Steam adresi Oyunlar/Steam'e gidecek", planNow.Moves.Any(m => m.FileName == "Steam Oyunu.url" && string.Join("/", m.DestPath) == "Oyunlar/Steam"), string.Join("; ", planNow.Moves.Select(m => m.FileName)));
                Check("plan: yalnızca yayıncısı belli olan (düşük güvenli) kısayol dokunulmadan bırakıldı", planNow.Skipped.Any(x => x.FileName == "Komut İstemi.lnk"), string.Join("; ", planNow.Skipped.Select(x => x.FileName)));
                var mover9 = new ShortcutMover(again, journal, backup, desktop);
                var urlPath = Path.Combine(desktop, "Steam Oyunu.url"); var urlHash = SafeMover.HashFile(urlPath);
                var res9 = new PlanExecutor(again, mover9).Execute(planNow, "selftest plan");
                var urlMoved = Path.Combine(desktop, "Oyunlar", "Steam", "Steam Oyunu.url");
                Check("plan uygulandı, hata yok", res9.Outcome.Failed == 0 && res9.Outcome.Moved == planNow.Moves.Count, string.Join("; ", res9.Messages));
                Check("kısayol yeni gerçek klasörde ve bayt bayt aynı", File.Exists(urlMoved) && SafeMover.HashFile(urlMoved) == urlHash);

                var steamDir = Path.Combine(desktop, "Oyunlar", "Steam");
                var iconSvc = new FolderIconService(new ShellNotifier());
                var mgr = new FolderIconManager(again, new AssetStore(paths.Assets, again), iconSvc, desktop);
                var steamNode = new FolderService(again).FindByPath(["Oyunlar", "Steam"])!;
                Check("klasör simgesi uygulandı", mgr.SetFromImage(steamNode.Id, TestIcon.RenderPngBytes(), "logo.png", FolderIconStyle.BadgeOnFolder));
                var st = iconSvc.Inspect(steamDir);
                Check("simge klasörün İÇİNDE ve desktop.ini'de GÖRELİ yol", st.HasVeyraUIIcon && st.IniIconResource is { } rel && !rel.Contains('\\') && !rel.Contains(':'), st.IniIconResource);
                var iconFile = Path.Combine(steamDir, st.IconFile ?? "yok");
                Check("simge dosyası Gizli+Sistem, klasör Salt-okunur (Gezgin'in okuması için)",
                    !winOnly || (File.GetAttributes(iconFile).HasFlag(FileAttributes.Hidden | FileAttributes.System) && File.GetAttributes(steamDir).HasFlag(FileAttributes.ReadOnly)),
                    $"{(File.Exists(iconFile) ? File.GetAttributes(iconFile).ToString() : "dosya yok")} / {File.GetAttributes(steamDir)}");
                Check("üretilen ICO tekrar okunabiliyor (256×256)", File.Exists(iconFile) && IcoDecoder.DecodeLargest(File.ReadAllBytes(iconFile)).Width == 256);

                var copy = Path.Combine(root, "SteamKopya");
                static void CopyDir(string from, string to) { Directory.CreateDirectory(to); foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f))); }
                CopyDir(steamDir, copy);
                Check("klasörü kopyalayınca simge dosyası ve desktop.ini de gelir (taşınabilirlik)", iconSvc.Inspect(copy).HasVeyraUIIcon);

                var merge = Path.Combine(root, "BirlestirmeTesti"); Directory.CreateDirectory(merge);
                File.WriteAllBytes(Path.Combine(merge, "desktop.ini"), DesktopIni.Parse(System.Text.Encoding.UTF8.GetBytes("[.ShellClassInfo]\r\nLocalizedResourceName=Benim Adım\r\n")).ToBytes());
                iconSvc.Apply(merge, FolderIconRenderer.BuildIco(null, FolderIconStyle.BadgeOnFolder));
                Check("var olan desktop.ini bozulmadan birleştirildi", DesktopIni.Parse(File.ReadAllBytes(Path.Combine(merge, "desktop.ini"))).Get(".ShellClassInfo", "LocalizedResourceName") == "Benim Adım" && iconSvc.Inspect(merge).HasVeyraUIIcon);
                iconSvc.Remove(merge);
                Check("simge kaldırılınca kullanıcının kendi ayarı kaldı", DesktopIni.Parse(File.ReadAllBytes(Path.Combine(merge, "desktop.ini"))).Get(".ShellClassInfo", "LocalizedResourceName") == "Benim Adım");

                var extracted = IconExtractor.Extract(notepad, 0, 256);
                Check("gerçek EXE'den simge çıkarıldı (notepad.exe)", extracted != null && extracted.OpaqueShare() > 0.05, extracted == null ? "null" : $"{extracted.Width}x{extracted.Height}, görünür {extracted.OpaqueShare():P0}");

                var mat = FolderMaterializer.Materialize(again, journal, desktop);
                Check("klasör ağacı gerçek (boş) klasörlere dönüştü", Directory.Exists(Path.Combine(desktop, "Programlar", "Yardımcı araçlar")) && mat.Conflicts.Count == 0);
                journal.Undo(mat.Batch.Id);
                Check("geri alınca boş klasörler silindi, içinde dosya olan kaldı", !Directory.Exists(Path.Combine(desktop, "Kişisel")) && File.Exists(urlMoved));

                mover9.Undo(res9.Outcome.BatchId);
                Check("plan geri alındı: kısayol masaüstüne döndü", File.Exists(urlPath) && SafeMover.HashFile(urlPath) == urlHash);
                try { iconSvc.Remove(steamDir); iconSvc.Remove(copy); } catch (IOException) { }
            }
        }
        catch (Exception e)
        {
            Check("beklenmeyen hata olmadan tamamlandı", false, e.ToString());
        }
        finally
        {
            if (!keep)
            {
                try { SqliteStoreCleanup(); SafeDelete.Tree(root); }
                catch (Exception e) { Console.WriteLine($"(geçici klasör silinemedi: {e.Message})"); }
            }
        }

        Console.WriteLine(_fail == 0 ? $"\nTÜMÜ GEÇTİ ({_total} kontrol)" : $"\n{_fail}/{_total} KONTROL KALDI");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Fake desktop + every top-level managed folder (recursive), same shape the real scan uses.</summary>
    private static IEnumerable<ScanLocation> Locations(SqliteStore store, string desktop)
    {
        yield return new ScanLocation(ShortcutLocations.UserDesktop, desktop);
        foreach (var f in store.Folders.Children(null))
            yield return new ScanLocation(ShortcutLocations.Managed, Path.Combine(desktop, f.Name), Recursive: true);
    }

    private static void SqliteStoreCleanup() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}
