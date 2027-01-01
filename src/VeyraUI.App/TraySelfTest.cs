using System.IO;
using System.Text;
using System.Threading;
using VeyraUI.App.Services;
using VeyraUI.Core.Watching;
using VeyraUI.Presentation.Demo;

namespace VeyraUI.App;

/// <summary>`VeyraUI.exe --tray-selftest`: checks the Windows-only background parts and writes tray-report.txt.</summary>
internal static class TraySelfTest
{
    public static int Run()
    {
        var report = new StringBuilder();
        var failed = 0;
        void Check(string name, Func<bool> test)
        {
            try
            {
                var ok = test();
                if (!ok) failed++;
                report.AppendLine((ok ? "PASS  " : "FAIL  ") + name);
            }
            catch (Exception e) { failed++; report.AppendLine($"FAIL  {name}: {e.GetType().Name}: {e.Message}"); }
        }

        using (var tray = new TrayIcon())
        {
            Check("tray icon added", tray.Show);
            Check("notification accepted by Windows", () => tray.TryShowBalloon("VeyraUI selftest", "Bu bildirimi gördün mü? / Do you see this?"));
            Thread.Sleep(6000);
        }

        var startup = new StartupRegistration("VeyraUISelfTest");   // a separate value: the real setting is not touched
        Check("startup entry written and read", () => { startup.Set(true); return startup.Read() == StartupRegistration.Command; });
        Check("startup entry removed", () => { startup.Set(false); return startup.Read() == null; });

        var dir = Directory.CreateTempSubdirectory("veyraui-watch-").FullName;
        try
        {
            Check("watcher sees a new shortcut", () =>
            {
                using var seen = new ManualResetEventSlim();
                using var watcher = new DesktopWatcher([dir], TimeSpan.FromMilliseconds(200), TimeSpan.FromHours(1), seen.Set);
                File.WriteAllText(Path.Combine(dir, "x.url"), "[InternetShortcut]\r\nURL=https://example.com\r\n");
                return seen.Wait(10_000);
            });
        }
        finally { Directory.Delete(dir, true); }

        // proves the native database library and the scanner work from wherever the app is installed
        Check("database opens and a demo desktop is scanned", () =>
        {
            using var demo = DemoEnvironment.Create("en");
            return demo.Backend.Refresh().Results.Count > 0;
        });

        File.WriteAllText("tray-report.txt", report.ToString());
        return failed == 0 ? 0 : 1;
    }
}
