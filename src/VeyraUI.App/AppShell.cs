using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using VeyraUI.App.Services;
#if !STORE_MSIX
using VeyraUI.App.Updates;
using VeyraUI.Presentation.Updates;
#endif
using VeyraUI.Presentation.Background;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.App;

/// <summary>Window lifetime: tray icon, "close hides while watching", opening from a notification.</summary>
internal sealed class AppShell : IDisposable
{
    private readonly Application _app;
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly AppServices _s;
    private readonly TrayIcon _tray = new();
    private readonly BackgroundController _background;
    private readonly bool _inBackground;
    private bool _exiting, _toldAboutTray;
#if !STORE_MSIX
    private readonly System.Windows.Threading.DispatcherTimer _daily = new() { Interval = TimeSpan.FromHours(24) };
#endif

    public AppShell(Application app, MainWindow window, MainViewModel vm, AppServices services, bool demo, bool inBackground)
    {
        _app = app; _window = window; _vm = vm; _s = services; _inBackground = inBackground;
        // demo mode must not write a Windows startup entry
#if STORE_MSIX
        _background = new BackgroundController(services, _tray, null);
#else
        _background = new BackgroundController(services, _tray, demo ? null : new StartupRegistration());
#endif
        _tray.Clicked += () => Open();
        _tray.BalloonClicked += () => Open("organize");
        _tray.Menu = BuildMenu;
        _tray.ColorsChanged += () => { if (_s.Settings.Theme == Core.Settings.ThemeMode.System) app.Dispatcher.BeginInvoke(() => ThemeManager.Apply(_s.Settings.Theme)); };
        window.Closing += OnClosing;
        app.SessionEnding += (_, _) => _exiting = true;   // never hold up a Windows shutdown
        services.SettingsChanged += _ => UpdateTray();

#if !STORE_MSIX
        var update = new UpdateViewModel(services, new VelopackUpdateService(), Quit);
        vm.Settings.Updater = update;
        _ = TellAboutUpdateAsync(update);
        _daily.Tick += async (_, _) => await TellAboutUpdateAsync(update);
        _daily.Start();
#endif

        UpdateTray();
        _background.Start();
        // the first-run assistant needs a window even on a background start
        if (!inBackground || !services.Settings.FirstRunCompleted) Open();
    }

    private void UpdateTray()
    {
        if (_s.Settings.BackgroundWatch || _inBackground) _tray.Show();
        else _tray.Hide();
    }

    public async void Open(string? page = null)
    {
        try
        {
            var firstTime = !_window.Ready.IsCompleted;
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
            await _window.Ready;
            if (!firstTime && !_s.IsBusy) await _s.RefreshAsync();
            if (page != null) await _vm.NavigateAsync(page);
        }
        catch (Exception e) { _s.ReportError(e); }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting || !_s.Settings.BackgroundWatch) return;
        e.Cancel = true;
        _window.Hide();
        if (!_toldAboutTray) _tray.Show("VeyraUI", AppServices.T("TrayStillRunning"));
        _toldAboutTray = true;
    }

    private void Quit()
    {
        _exiting = true;
        _app.Shutdown();
    }

#if !STORE_MSIX
    private async Task TellAboutUpdateAsync(UpdateViewModel update)
    {
        try
        {
            if (!_s.Settings.CheckForUpdates || await update.CheckQuietlyAsync() is not { } version) return;
            var text = AppServices.F("UpdateAvailable", version);
            if (_inBackground) _tray.Show("VeyraUI", text);
            else _s.Notify(text);
        }
        catch (Exception e) { _s.ReportError(e); }
    }
#endif

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = AppServices.T(key) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("TrayOpen", () => Open());
        Add("TrayCheckNow", () => { if (_background.Check() == 0) _tray.Show("VeyraUI", AppServices.T("TrayNothingNew")); });
        Add("TrayExit", () =>
        {
            if (_s.IsBusy) return;   // never quit in the middle of moving files
            Quit();
        });
        return menu;
    }

    public void Dispose()
    {
#if !STORE_MSIX
        _daily.Stop();
#endif
        _background.Dispose();
        _tray.Dispose();
    }
}
