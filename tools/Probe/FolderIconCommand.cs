using VeyraUI.Core.Icons;

namespace VeyraUI.Probe;

public static class FolderIconCommand
{
    private static string Root => Path.Combine(KnownFolders.Desktop(), "DO_Probe_Test");
    private static string A => Path.Combine(Root, "A_ikon_klasor_icinde");
    private static string B => Path.Combine(Root, "B_ikon_appdata_icinde");
    private static string C => Path.Combine(Root, "C_kontrol_ikonsuz");
    private static string Store => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopOrganizerProbe", "icons");

    public static int Run(string[] args)
    {
        var sub = args.Length > 0 ? args[0] : "apply";
        switch (sub)
        {
            case "apply":
                Directory.CreateDirectory(A); Directory.CreateDirectory(B); Directory.CreateDirectory(C);
                Console.WriteLine("A -> " + FolderIcon.Apply(A, TestIcon.BuildIco((255, 120, 0), (255, 200, 0)), IconPlacement.InsideFolder, Store));
                Console.WriteLine("B -> " + FolderIcon.Apply(B, TestIcon.BuildIco((0, 90, 255), (0, 200, 255)), IconPlacement.External, Store));
                Console.WriteLine("\nMasaüstündeki 'DO_Probe_Test' klasörünü aç. A turuncu, B mavi yuvarlak simge göstermeli; C normal klasör kalmalı.");
                Console.WriteLine("Hemen güncellenmediyse: DOProbe foldericon refresh 2   (olmazsa 3)");
                return 0;
            case "change":
                Console.WriteLine("A -> " + FolderIcon.Apply(A, TestIcon.BuildIco((0, 170, 60), (180, 255, 80)), IconPlacement.InsideFolder, Store));
                Console.WriteLine("B -> " + FolderIcon.Apply(B, TestIcon.BuildIco((150, 0, 200), (255, 80, 200)), IconPlacement.External, Store));
                Console.WriteLine("\nA yeşil, B mor olmalı (logo değişince simge yenilensin diye yeni dosya adı kullanıldı).");
                return 0;
            case "refresh":
                var level = args.Length > 1 && int.TryParse(args[1], out var l) ? l : 2;
                foreach (var f in new[] { A, B, C }) if (Directory.Exists(f)) FolderIcon.Notify(f, level);
                Console.WriteLine($"Bildirim seviyesi {level} gönderildi.");
                return 0;
            case "status":
                foreach (var f in new[] { A, B, C })
                {
                    Console.WriteLine($"\n{f}\n  var: {Directory.Exists(f)}  öznitelik: {(Directory.Exists(f) ? File.GetAttributes(f).ToString() : "-")}");
                    var ini = Path.Combine(f, "desktop.ini");
                    if (File.Exists(ini)) Console.WriteLine("  desktop.ini:\n    " + File.ReadAllText(ini).Replace("\r\n", "\n    "));
                }
                return 0;
            case "cleanup":
                foreach (var f in new[] { A, B, C })
                {
                    if (!Directory.Exists(f)) continue;
                    FolderIcon.Remove(f);
                    if (!Directory.EnumerateFileSystemEntries(f).Any()) Directory.Delete(f);
                    else Console.WriteLine("Klasör boş değil, silinmedi: " + f);
                }
                if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
                if (Directory.Exists(Store)) { foreach (var i in Directory.EnumerateFiles(Store)) { File.SetAttributes(i, FileAttributes.Normal); File.Delete(i); } Directory.Delete(Store); }
                Console.WriteLine("Temizlendi.");
                return 0;
            default:
                Console.WriteLine("foldericon [apply|change|refresh [2|3]|status|cleanup]");
                return 1;
        }
    }
}
