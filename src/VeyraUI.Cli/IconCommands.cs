using VeyraUI.Core;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Text;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

internal static class IconCommands
{
    private static FolderIconStyle Style(string[] args, AppSettings s) => Commands.Opt(args, "--style") switch
    {
        "logo" => FolderIconStyle.LogoOnly, "badge" => FolderIconStyle.BadgeOnFolder, _ => s.FolderIconStyle,
    };

    public static int Run(VeyraUIPaths paths, string[] args)
    {
        var sub = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        var positional = args.Skip(2).Where(a => !a.StartsWith("--")).ToList();
        // options that take a value must not be mistaken for positional arguments
        var valueOpts = new HashSet<string> { "--image", "--exe", "--out", "--index", "--size", "--style", "--shortcut", "--data", "--lang" };
        positional = args.Skip(2).Where((a, i) => !a.StartsWith("--") && !(i + 2 > 2 && valueOpts.Contains(args[i + 1]))).ToList();

        if (sub == "preview") return Preview(args);
        if (sub == "extract") return Extract(args);

        using var store = Pipeline.OpenStore(paths);
        var settings = new SettingsService(store).Load();
        var desktop = DesktopLocations.UserDesktop();
        var svc = new FolderService(store);
        var manager = new FolderIconManager(store, new AssetStore(paths.Assets, store), new FolderIconService(new ShellNotifier()), desktop);
        var style = Style(args, settings);

        FolderNode? Folder()
        {
            var path = positional.FirstOrDefault();
            if (path == null) { Console.WriteLine("Klasör yolunu yaz, örnek: \"Oyunlar/Steam\""); return null; }
            var f = svc.FindByPath(path.Split('/', StringSplitOptions.RemoveEmptyEntries));
            if (f == null) Console.WriteLine($"Klasör bulunamadı: {path}  ('veyraui folders list' ile bak)");
            return f;
        }

        switch (sub)
        {
            case "set":
            {
                var f = Folder(); var img = Commands.Opt(args, "--image");
                if (f == null) return 1;
                if (img == null || !File.Exists(img)) { Console.WriteLine("Kullanım: veyraui icon set \"Oyunlar/Steam\" --image logo.png [--style badge|logo]"); return 1; }
                try { Console.WriteLine(manager.SetFromImage(f.Id, File.ReadAllBytes(img), Path.GetFileName(img), style) ? "Simge uygulandı." : "Logo kaydedildi; klasör diskte olmadığı için simge klasör oluşturulunca uygulanacak."); return 0; }
                catch (Exception e) when (e is NotSupportedException or InvalidDataException) { Console.WriteLine("Logo kullanılamadı: " + e.Message); return 1; }
            }
            case "from-exe":
            case "from-shortcut":
            {
                var f = Folder(); if (f == null) return 1;
                var (src, idx) = sub == "from-exe" ? (Commands.Opt(args, "--exe"), int.TryParse(Commands.Opt(args, "--index"), out var i0) ? i0 : 0) : ShortcutIconSource(store, Commands.Opt(args, "--shortcut"));
                if (src == null) { Console.WriteLine("Simge kaynağı bulunamadı (--exe yol  veya  --shortcut \"Ad.lnk\")."); return 1; }
                var logo = IconExtractor.Extract(src, idx);
                if (logo == null) { Console.WriteLine("Bu dosyadan simge çıkarılamadı: " + src); return 1; }
                manager.SetFromImage(f.Id, ImageOps.ToPng(logo), Path.GetFileNameWithoutExtension(src) + ".png", style);
                Console.WriteLine($"Simge uygulandı ({logo.Width}×{logo.Height} kaynaktan).");
                return 0;
            }
            case "remove":
            {
                var f = Folder(); if (f == null) return 1;
                manager.Clear(f.Id); Console.WriteLine("Simge kaldırıldı (desktop.ini içindeki diğer ayarlara dokunulmadı)."); return 0;
            }
            case "repair":
            {
                var r = manager.Repair(style);
                Console.WriteLine($"Yeniden yazılan: {r.Applied}, klasörü diskte olmayan: {r.SkippedNoFolderOnDisk}, hata: {r.Failures.Count}");
                foreach (var m in r.Failures) Console.WriteLine("  - " + m);
                return r.Failures.Count == 0 ? 0 : 2;
            }
            case "inspect":
            {
                var f = Folder(); if (f == null) return 1;
                var st = new FolderIconService(new NullShellNotifier()).Inspect(svc.GetFullPath(desktop, f.Id));
                Console.WriteLine($"VeyraUI simgesi: {st.HasVeyraUIIcon}, dosya: {st.IconFile ?? "-"}, desktop.ini var: {st.IniPresent}, klasör salt-okunur: {st.FolderReadOnly}, IconResource: {st.IniIconResource ?? "-"}");
                return 0;
            }
            case "auto": return Auto(paths, store, args, settings, manager, desktop);
            default:
                Console.WriteLine("veyraui icon set|from-exe|from-shortcut|remove|repair|inspect|auto|preview|extract  (ayrıntı: veyraui help)");
                return 1;
        }
    }

    private static (string?, int) ShortcutIconSource(VeyraUI.Storage.Sqlite.SqliteStore store, string? name)
    {
        if (name == null) return (null, 0);
        var rec = store.Shortcuts.List().FirstOrDefault(s => s.FileName.Equals(name, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(s.FileName).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (rec == null) return (null, 0);
        if (!string.IsNullOrEmpty(rec.IconPath) && File.Exists(rec.IconPath)) return (rec.IconPath, rec.IconIndex);
        return (rec.Target, 0);
    }

    private static int Preview(string[] args)
    {
        var img = Commands.Opt(args, "--image"); var outFile = Commands.Opt(args, "--out") ?? "icon-preview.png";
        RgbaImage? logo = null;
        if (img != null)
        {
            try { logo = ImageLoader.Load(File.ReadAllBytes(img)); }
            catch (Exception e) when (e is IOException or NotSupportedException or InvalidDataException) { Console.WriteLine("Logo okunamadı: " + e.Message); return 1; }
        }
        var style = Commands.Opt(args, "--style") == "logo" ? FolderIconStyle.LogoOnly : FolderIconStyle.BadgeOnFolder;
        File.WriteAllBytes(outFile, ImageOps.ToPng(FolderIconRenderer.Render(logo, style)));
        File.WriteAllBytes(Path.ChangeExtension(outFile, ".ico"), FolderIconRenderer.BuildIco(logo, style));
        Console.WriteLine($"Yazıldı: {outFile} ve {Path.ChangeExtension(outFile, ".ico")}");
        return 0;
    }

    private static int Extract(string[] args)
    {
        var exe = Commands.Opt(args, "--exe"); var outFile = Commands.Opt(args, "--out") ?? "extracted.png";
        if (exe == null) { Console.WriteLine("Kullanım: veyraui icon extract --exe \"C:\\...\\program.exe\" [--index 0] [--out dosya.png]"); return 1; }
        var img = IconExtractor.Extract(exe, int.TryParse(Commands.Opt(args, "--index"), out var i) ? i : 0, int.TryParse(Commands.Opt(args, "--size"), out var s) ? s : 256);
        if (img == null) { Console.WriteLine("Simge çıkarılamadı."); return 1; }
        File.WriteAllBytes(outFile, ImageOps.ToPng(img));
        Console.WriteLine($"{img.Width}×{img.Height} simge yazıldı: {outFile}  (görünür piksel oranı {img.OpaqueShare():P0})");
        return 0;
    }

    /// <summary>For folders bound to a platform or publisher: use the real icon of that platform's launcher / that publisher's best-known program.</summary>
    private static int Auto(VeyraUIPaths paths, VeyraUI.Storage.Sqlite.SqliteStore store, string[] args, AppSettings settings, FolderIconManager manager, string desktop)
    {
        var p = Pipeline.Run(store, paths, args);
        var svc = new FolderService(store);
        var plan = new List<(FolderNode Folder, string Why, string Source, int Index)>();
        foreach (var b in store.FolderBindings.List().Where(b => b.EntityKind is BindingKinds.Platform or BindingKinds.Publisher))
        {
            var folder = store.Folders.Get(b.FolderId);
            if (folder == null || (folder.IconAssetId != null && !args.Contains("--force"))) continue;
            ClassifiedShortcut? rep = b.EntityKind == BindingKinds.Platform
                ? p.Results.Where(r => r.Result.Kind == EntryKind.Launcher && r.Result.PlatformName != null && Names.Key(r.Result.PlatformName) == b.EntityKey).OrderByDescending(r => r.Result.Score).FirstOrDefault()
                : p.Results.Where(r => r.Result.Kind == EntryKind.Program && r.Result.PublisherName != null && Names.Key(r.Result.PublisherName) == b.EntityKey && !r.Result.IsUnknown).OrderByDescending(r => r.Result.Score).FirstOrDefault();
            if (rep == null) continue;
            var src = !string.IsNullOrEmpty(rep.Shortcut.IconPath) && File.Exists(rep.Shortcut.IconPath) ? (rep.Shortcut.IconPath, rep.Shortcut.IconIndex) : (rep.Shortcut.Target, 0);
            if (src.Item1 == null) continue;
            plan.Add((folder, $"{b.EntityKind} {rep.Result.PlatformName ?? rep.Result.PublisherName}  ←  {rep.Shortcut.FileName}", src.Item1, src.Item2));
        }
        Console.WriteLine($"{plan.Count} klasör için uygulamanın kendi simgesi kullanılabilir:");
        foreach (var x in plan) Console.WriteLine($"  {string.Join("/", svc.GetSegments(x.Folder.Id)),-30}  {x.Why}");
        if (plan.Count == 0 || !args.Contains("--apply")) { if (plan.Count > 0) Console.WriteLine("\nUygulamak için: veyraui icon auto --apply"); return 0; }
        if (!args.Contains("--yes")) { Console.Write("Bu simgeler uygulansın mı? (evet/hayır): "); if (Console.ReadLine()?.Trim().ToLowerInvariant() is not ("evet" or "e")) { Console.WriteLine("İptal edildi."); return 1; } }
        var style = Style(args, settings); var ok = 0;
        foreach (var x in plan)
        {
            var logo = IconExtractor.Extract(x.Source, x.Index);
            if (logo == null) { Console.WriteLine($"  atlandı (simge çıkarılamadı): {x.Source}"); continue; }
            manager.SetFromImage(x.Folder.Id, ImageOps.ToPng(logo), Path.GetFileNameWithoutExtension(x.Source) + ".png", style); ok++;
        }
        Console.WriteLine($"{ok} klasöre simge uygulandı.");
        return 0;
    }
}
