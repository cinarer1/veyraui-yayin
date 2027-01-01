using VeyraUI.Core.Safety;
using VeyraUI.Core.Shortcuts;

namespace VeyraUI.Probe;

public static class MoveTestCommand
{
    private static int _fail;

    private static void Check(string name, bool ok, string? detail = null)
    {
        Console.WriteLine($"  {(ok ? "GEÇTİ " : "KALDI ")} {name}{(!ok && detail != null ? "  -> " + detail : "")}");
        if (!ok) _fail++;
    }

    public static int Run(bool onDesktop)
    {
        var baseDir = onDesktop ? KnownFolders.Desktop() : Path.Combine(Path.GetTempPath(), "DO_Probe_Move");
        Directory.CreateDirectory(baseDir);
        var journal = Path.Combine(Path.GetTempPath(), "DO_Probe_Journal");
        var lnk = Path.Combine(baseDir, "DO_Probe_Test.lnk");
        var url = Path.Combine(baseDir, "DO_Probe_Test.url");
        var destDir = Path.Combine(baseDir, "DO_Probe_Move", "Alt");
        Console.WriteLine($"Test konumu: {baseDir}\n");

        var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        ShellLink.Create(lnk, notepad, "\"C:\\Test Klasör\\a b.txt\" --bayrak=1", Environment.SystemDirectory, Path.Combine(Environment.SystemDirectory, "shell32.dll"), 3, "Probe test kısayolu");
        File.WriteAllText(url, "[InternetShortcut]\r\nURL=steam://rungameid/730\r\nIconFile=C:\\x\\y.ico\r\nIconIndex=0\r\n");

        var before = ShellLink.Read(lnk);
        var hashBefore = SafeMover.HashFile(lnk);
        var urlHashBefore = SafeMover.HashFile(url);
        var m = new SafeMover(journal);

        Console.WriteLine("1) Taşıma");
        var batch = m.Execute([(lnk, Path.Combine(destDir, Path.GetFileName(lnk))), (url, Path.Combine(destDir, Path.GetFileName(url)))], "probe move");
        Check("iki dosya Done", batch.Count(EntryState.Done) == 2, string.Join("; ", batch.Entries.Select(e => e.Error)));
        Check("kaynaklar kalktı", !File.Exists(lnk) && !File.Exists(url));
        var moved = Path.Combine(destDir, Path.GetFileName(lnk));
        Check("lnk bayt-bayt aynı", File.Exists(moved) && SafeMover.HashFile(moved) == hashBefore);
        Check("url bayt-bayt aynı", SafeMover.HashFile(Path.Combine(destDir, Path.GetFileName(url))) == urlHashBefore);
        var after = ShellLink.Read(moved);
        Check("COM ile okunan hedef/argüman/çalışma dizini/simge/açıklama aynı", after == before, $"önce={before} sonra={after}");

        Console.WriteLine("2) Çakışma (üzerine yazmama)");
        ShellLink.Create(lnk, notepad, "FARKLI", null, null, 0, null);
        var b2 = m.Execute([(lnk, moved)], "probe collision");
        Check("çakışan taşıma reddedildi", b2.Count(EntryState.Failed) == 1);
        Check("hedefteki dosya değişmedi", SafeMover.HashFile(moved) == hashBefore);
        Check("kaynak dosya yerinde", File.Exists(lnk));
        File.Delete(lnk);

        Console.WriteLine("3) Geri alma");
        var u = m.Undo(batch.Id);
        Check("iki dosya RolledBack", u.Count(EntryState.RolledBack) == 2);
        Check("lnk eski yerinde ve aynı", File.Exists(lnk) && SafeMover.HashFile(lnk) == hashBefore);
        Check("oluşturulan klasörler temizlendi", !Directory.Exists(Path.Combine(baseDir, "DO_Probe_Move")));

        File.Delete(lnk); File.Delete(url);
        if (!onDesktop) { try { Directory.Delete(baseDir, true); } catch { } }
        Console.WriteLine(_fail == 0 ? "\nTÜMÜ GEÇTİ" : $"\n{_fail} KONTROL KALDI");
        return _fail == 0 ? 0 : 1;
    }
}
