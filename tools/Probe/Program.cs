using VeyraUI.Probe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Bu araç yalnızca Windows'ta çalışır (Windows API'lerini dener).");
            return 2;
        }

        var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
        var rest = args.Skip(1).ToArray();
        var redact = new Redactor(!rest.Contains("--no-redact"));
        var outDir = Path.Combine(Environment.CurrentDirectory, "probe-output");
        Directory.CreateDirectory(outDir);

        try
        {
            switch (cmd)
            {
                case "scan": return ScanCommand.Run(outDir, redact);
                case "installed": return InstalledCommand.Run(outDir, redact);
                case "all":
                    var rc = 0;
                    try { rc += ScanCommand.Run(outDir, redact); }
                    catch (Exception e) { Console.WriteLine("scan HATA: " + e.Message); rc++; }
                    Console.WriteLine("\n-----------------------------------------\n");
                    try { rc += InstalledCommand.Run(outDir, redact); }
                    catch (Exception e) { Console.WriteLine("installed HATA: " + e.Message); rc++; }
                    return rc;
                case "foldericon": return FolderIconCommand.Run(rest);
                case "movetest": return MoveTestCommand.Run(rest.Contains("--desktop"));
                default:
                    Console.WriteLine("""
                        DOProbe - Aşama 0 deneme aracı

                          DOProbe all                 Salt-okunur: masaüstü kısayolları + kurulu uygulamalar + oyun platformları
                          DOProbe scan                Sadece masaüstü/oyun taraması
                          DOProbe installed           Sadece kurulu uygulama kayıtları
                          DOProbe movetest            Güvenli taşıma/geri alma testi (geçici klasörde)
                          DOProbe movetest --desktop  Aynı test, gerçek masaüstünde (sadece kendi oluşturduğu test dosyalarına dokunur)
                          DOProbe foldericon apply    Klasör simgesi denemesi (masaüstünde DO_Probe_Test klasörü oluşturur)
                          DOProbe foldericon change|refresh [2|3]|status|cleanup

                        Raporlarda kullanıcı adı/profil yolu varsayılan olarak maskelenir (--no-redact ile kapatılır).
                        Hiçbir komut kısayol/oyun/program dosyanı taşımaz, silmez veya değiştirmez.
                        """);
                    return 0;
            }
        }
        catch (Exception e)
        {
            Console.WriteLine("BEKLENMEYEN HATA: " + e);
            return 99;
        }
    }
}
