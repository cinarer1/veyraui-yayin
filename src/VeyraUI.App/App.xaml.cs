using System.Diagnostics;
using System.Globalization;
using System.IO;
using VeyraUI.Core.Storage;
using VeyraUI.Storage.Sqlite;
using System.Windows;
using VeyraUI.App.Services;
using VeyraUI.Core;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Backend;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.ViewModels;
using VeyraUI.Windows;

namespace VeyraUI.App;

public partial class App : Application
{
    private DemoEnvironment? _demo;
    private SingleInstance? _instance;
    private AppShell? _shell;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "VeyraUI", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        var args = e.Args;
#if !STORE_MSIX
        if (args.Contains("--tray-selftest")) { Shutdown(TraySelfTest.Run()); return; }
#endif
        var diag = args.Contains("--ui-diag");
        // one VeyraUI per user session: a second start only brings the first one to the front
        if (!diag && !args.Contains("--demo"))
        {
            _instance = SingleInstance.TryAcquire(signalOther: !args.Contains("--background"));
            if (_instance == null) { Shutdown(); return; }
        }
        var demo = args.Contains("--demo") || diag && !args.Contains("--real");
        var dataIdx = Array.IndexOf(args, "--data");

        VeyraUIBackend backend;
        if (demo) { _demo = DemoEnvironment.Create(args.Contains("--en") ? "en" : "tr"); backend = _demo.Backend; }
        else
        {
            var paths = dataIdx >= 0 && dataIdx + 1 < args.Length ? new VeyraUIPaths(args[dataIdx + 1]) : VeyraUIPaths.ForLocalAppData();
            var providers = new BackendProviders
            {
                Reader = new ShellLinkReader(), Installed = new InstalledAppsRegistry(), Launchers = new WindowsLauncherSource(), Desktop = new WindowsDesktopLocations(),
                Exe = new ExeInfoProvider(true), Notifier = new ShellNotifier(), Icons = new WindowsIconExtractor(),
            };
            if (OpenWithRecovery(paths, providers) is not { } opened) { Shutdown(1); return; }
            backend = opened;
            // a failed daily copy must never stop the app
            try { backend.BackupDatabaseDaily(); }
            catch (Exception ex) when (ex is StoreException or IOException or UnauthorizedAccessException) { Debug.WriteLine("Daily backup failed: " + ex.Message); }
        }

        var services = new AppServices(backend, new WpfDispatcher(Dispatcher), new WpfDialogService(() => MainWindow), new WpfFilePicker(), new WpfShellService());
        DispatcherUnhandledException += (_, ex) => services.Errors.Add(ex.Exception);
        ThemeManager.Apply(services.Settings.Theme);
        services.SettingsChanged += s => ThemeManager.Apply(s.Theme);
        Loc.Instance.SetLanguage(services.Settings.Language);

        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        // screenshots show the update panel too
#if !STORE_MSIX
        if (diag) vm.Settings.Updater = new VeyraUI.Presentation.Updates.UpdateViewModel(services, new VeyraUI.App.Updates.VelopackUpdateService(), () => { });
#endif
        if (diag) { window.Show(); _ = UiDiag.RunAsync(vm, services, args); return; }
        window.StartUp();
        _shell = new AppShell(this, window, vm, services, demo, inBackground: args.Contains("--background"));
        _instance?.OnSignal(() => Dispatcher.BeginInvoke(() => _shell.Open()));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shell?.Dispose();
        _instance?.Dispose();
        _demo?.Dispose();
        base.OnExit(e);
    }

    // the settings live in the damaged database, so this question uses the Windows language
    private static VeyraUIBackend? OpenWithRecovery(VeyraUIPaths paths, BackendProviders providers)
    {
        try { return VeyraUIBackend.Open(paths, providers); }
        catch (StoreException e) when (e.Kind == StoreError.Corrupt)
        {
            var tr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
            var answer = MessageBox.Show(tr
                    ? "VeyraUI veritabanı bozulmuş. Son sağlam yedekten geri yüklensin mi?\n\nBozuk dosya silinmez, yanında saklanır. Kısayollarına dokunulmaz."
                    : "The VeyraUI database is damaged. Restore it from the latest good backup?\n\nThe damaged file is kept, not deleted. Your shortcuts are not touched.",
                "VeyraUI", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return null;
            var result = DatabaseRecovery.Recover(paths.Database, paths.DatabaseBackups, DateTimeOffset.UtcNow);
            var backend = VeyraUIBackend.Open(paths, providers);
            MessageBox.Show((result.RestoredFrom != null
                    ? (tr ? "Yedekten geri yüklendi." : "Restored from a backup.")
                    : (tr ? "Sağlam yedek bulunamadı; boş bir veritabanıyla başlanıyor." : "No good backup was found; starting with an empty database."))
                + "\n\n" + result.KeptAs, "VeyraUI", MessageBoxButton.OK, MessageBoxImage.Information);
            return backend;
        }
    }
}
