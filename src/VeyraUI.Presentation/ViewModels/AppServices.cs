using System.Collections.ObjectModel;
using VeyraUI.Core.Settings;
using VeyraUI.Presentation.Backend;

namespace VeyraUI.Presentation.ViewModels;

/// <summary>Shared state and helpers every page uses: backend, dialogs, busy indicator, toasts, the current desktop snapshot, settings.</summary>
public sealed class AppServices : ObservableObject, IDisposable
{
    private readonly List<System.ComponentModel.PropertyChangedEventHandler> _languageHandlers = new();

    /// <summary>Subscribes to language changes. Dispose the returned token (or the services) to stop listening.</summary>
    public IDisposable OnLanguageChanged(Action action)
    {
        System.ComponentModel.PropertyChangedEventHandler h = (_, e) => { if (e.PropertyName == "Item[]") action(); };
        _languageHandlers.Add(h); Loc.Instance.PropertyChanged += h;
        return new Unsubscribe(() => { Loc.Instance.PropertyChanged -= h; _languageHandlers.Remove(h); });
    }

    public void Dispose()
    {
        foreach (var h in _languageHandlers) Loc.Instance.PropertyChanged -= h;
        _languageHandlers.Clear();
    }

    private sealed class Unsubscribe(Action action) : IDisposable { public void Dispose() => action(); }

    private int _busyCount;
    private string _busyText = "";
    private DesktopSnapshot? _snapshot;

    public AppServices(VeyraUIBackend backend, IDispatcher dispatcher, IDialogService dialogs, IFilePicker files, IShellService shell)
    { Backend = backend; Dispatcher = dispatcher; Dialogs = dialogs; Files = files; Shell = shell; Settings = backend.LoadSettings(); }

    public VeyraUIBackend Backend { get; }
    public IDispatcher Dispatcher { get; }
    public IDialogService Dialogs { get; }
    public IFilePicker Files { get; }
    public IShellService Shell { get; }
    public Loc Loc => Loc.Instance;

    public AppSettings Settings { get; private set; }
    public event Action<AppSettings>? SettingsChanged;
    public event Action? SnapshotChanged;

    public ObservableCollection<ToastViewModel> Toasts { get; } = new();
    public int ToastLifetimeMs { get; set; } = 5000;

    public bool IsBusy => _busyCount > 0;
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    public DesktopSnapshot? Snapshot { get => _snapshot; private set => Set(ref _snapshot, value); }

    public static string T(string key) => Loc.Instance[key];
    public static string F(string key, params object[] args) => Loc.Instance.Format(key, args);

    /// <summary>Runs blocking backend work off the UI thread while showing the busy overlay.</summary>
    public async Task<TResult> RunBusyAsync<TResult>(string textKey, Func<TResult> work)
    {
        _busyCount++; BusyText = T(textKey); Raise(nameof(IsBusy));
        try { return await Task.Run(work); }
        finally { _busyCount--; Raise(nameof(IsBusy)); }
    }

    public Task RunBusyAsync(string textKey, Action work) => RunBusyAsync<int>(textKey, () => { work(); return 0; });

    public async Task RefreshAsync()
    {
        Snapshot = await RunBusyAsync("BusyScanning", () => Backend.Refresh());
        SnapshotChanged?.Invoke();
    }

    public void ApplySettings(AppSettings s)
    {
        Settings = s; Backend.SaveSettings(s); Loc.Instance.SetLanguage(s.Language);
        SettingsChanged?.Invoke(s);
    }

    // ---- notifications ----
    public void Notify(string text, ToastKind kind = ToastKind.Info)
    {
        ToastViewModel? toast = null;
        toast = new ToastViewModel(text, kind, t => Dispatcher.Post(() => Toasts.Remove(t)));
        Toasts.Add(toast);
        if (ToastLifetimeMs > 0) _ = DismissLater(toast);
    }

    public void NotifyKey(string key, ToastKind kind = ToastKind.Info, params object[] args) => Notify(args.Length == 0 ? T(key) : F(key, args), kind);

    private async Task DismissLater(ToastViewModel t) { await Task.Delay(ToastLifetimeMs); t.Dismiss(); }

    public Core.Reporting.ErrorLog Errors { get; } = new();

    public void ReportError(Exception e)
    {
        Errors.Add(e);
        if (e is VeyraUI.Core.VeyraUIException de && Loc.Has("Err_" + de.Code)) { Notify(T("Err_" + de.Code), ToastKind.Error); return; }
        Notify(F("ErrorGeneric", e.Message), ToastKind.Error);
    }

    public Task<bool> ConfirmAsync(string titleKey, IReadOnlyList<string> lines, string confirmKey = "Confirm", bool danger = false)
        => Dialogs.ShowAsync(new ConfirmDialogViewModel(T(titleKey), lines, T(confirmKey), T("Cancel"), danger));
}

public abstract class PageViewModel(AppServices services) : ObservableObject
{
    protected AppServices S { get; } = services;
    public abstract string TitleKey { get; }
    public virtual Task OnShownAsync() => Task.CompletedTask;
    public virtual void OnSnapshotChanged() { }

    /// <summary>Wraps a handler so that errors become a toast instead of an unhandled exception.</summary>
    protected AsyncRelayCommand Cmd(Func<Task> run, Func<bool>? can = null) => new(run, can, S.ReportError);
    protected AsyncRelayCommand Cmd(Func<object?, Task> run, Func<object?, bool>? can = null) => new(run, can, S.ReportError);
}
