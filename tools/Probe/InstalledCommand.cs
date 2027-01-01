using System.Text.Json;
using Microsoft.Win32;

namespace VeyraUI.Probe;

public sealed record InstalledApp(string Name, string? Publisher, string? Version, string? InstallLocation, string? DisplayIcon, string Source);

public static class InstalledCommand
{
    public static int Run(string outDir, Redactor red)
    {
        var apps = new List<InstalledApp>();
        void Read(RegistryHive hive, RegistryView view, string label)
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var root = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) return;
            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub);
                var name = k?.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (k!.GetValue("SystemComponent") is int sc && sc == 1) continue;
                apps.Add(new(name, k.GetValue("Publisher") as string, k.GetValue("DisplayVersion") as string,
                    k.GetValue("InstallLocation") as string, k.GetValue("DisplayIcon") as string, label));
            }
        }
        Read(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64");
        Read(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32");
        Read(RegistryHive.CurrentUser, RegistryView.Default, "HKCU");

        var startMenuUser = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
        var startMenuAll = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        // Skip reparse points (legacy junctions such as "Start Menu\Programlar" deny access) and ignore unreadable folders.
        int Count(string d)
        {
            if (!Directory.Exists(d)) return 0;
            try
            {
                var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                return Directory.EnumerateFiles(d, "*.lnk", o).Count();
            }
            catch (Exception) { return -1; }
        }
        var smUser = Count(startMenuUser); var smAll = Count(startMenuAll);

        Console.WriteLine($"Kurulu uygulama kaydı (benzersiz ad): {apps.Select(a => a.Name).Distinct().Count()}");
        Console.WriteLine("Yayıncıya göre ilk 15:");
        foreach (var g in apps.Where(a => a.Publisher != null).GroupBy(a => a.Publisher!).OrderByDescending(g => g.Count()).Take(15))
            Console.WriteLine($"  {g.Count(),3}  {g.Key}");
        Console.WriteLine($"Başlat menüsü kısayolları: kullanıcı {smUser}, ortak {smAll}");

        var path = Path.Combine(outDir, "installed-report.json");
        File.WriteAllText(path, red.SerializeAndRedact(new { apps, StartMenuUser = smUser, StartMenuAll = smAll }));
        Console.WriteLine($"Rapor yazıldı: {path}");
        return 0;
    }
}
