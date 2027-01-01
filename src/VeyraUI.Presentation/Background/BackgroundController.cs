using VeyraUI.Core.Settings;
using VeyraUI.Core.Watching;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.Presentation.Background;

public interface IStartupRegistration
{
    /// <summary>Adds or removes the "start with Windows" entry.</summary>
    void Set(bool enabled);
}

public interface IDesktopNotifier { void Show(string title, string text); }

/// <summary>Applies the background settings and tells the user about new shortcuts. It never moves anything.</summary>
public sealed class BackgroundController : IDisposable
{
    private readonly AppServices _s;
    private readonly IReadOnlyList<string> _folders;
    private readonly NewShortcutDetector _detector;
    private readonly IDesktopNotifier _notifier;
    private readonly IStartupRegistration? _startup;
    private readonly TimeSpan _debounce;
    private DesktopWatcher? _watcher;
    private (bool Watch, int Minutes, bool Startup)? _applied;

    public BackgroundController(AppServices services, IDesktopNotifier notifier, IStartupRegistration? startup, TimeSpan? debounce = null)
    {
        _s = services; _notifier = notifier; _startup = startup; _debounce = debounce ?? TimeSpan.FromSeconds(3);
        _folders = new[] { services.Backend.DesktopRoot, services.Backend.SharedDesktopRoot }.OfType<string>().ToList();
        _detector = new NewShortcutDetector(_folders, Path.Combine(services.Backend.Paths.Root, "watch-state.json"));
        _s.SettingsChanged += Apply;
        _s.SnapshotChanged += Absorb;
    }

    public bool IsWatching => _watcher != null;

    public void Start()
    {
        Apply(_s.Settings);
        if (IsWatching) Check();   // what arrived while VeyraUI was closed
    }

    public void Apply(AppSettings settings)
    {
        var next = (settings.BackgroundWatch, settings.ScanIntervalMinutes, settings.StartWithWindows);
        var previous = _applied;
        if (previous == next) return;
        _applied = next;

        if (previous?.Startup != next.StartWithWindows)
        {
            try { _startup?.Set(next.StartWithWindows); }
            catch (Exception e) { _s.ReportError(e); }
        }

        if (previous is { } p && p.Watch == next.BackgroundWatch && p.Minutes == next.ScanIntervalMinutes) return;
        _watcher?.Dispose(); _watcher = null;
        if (!next.BackgroundWatch) return;
        // switching watching on starts from "now"; shortcuts already there are not news
        if (previous is { Watch: false }) _detector.Check();
        _watcher = new DesktopWatcher(_folders, _debounce, TimeSpan.FromMinutes(next.ScanIntervalMinutes), () => _s.Dispatcher.Post(() => Check()));
    }

    /// <summary>Looks once. Returns how many new shortcuts there were.</summary>
    public int Check()
    {
        // while VeyraUI itself is working (e.g. undo puts files back) wait for its own refresh to record them
        if (_s.IsBusy) return 0;
        var added = _detector.Check();
        if (added.Count > 0 && _s.Settings.NotificationsEnabled)
        {
            var names = string.Join(", ", added.Take(3).Select(Path.GetFileNameWithoutExtension)) + (added.Count > 3 ? "…" : "");
            _notifier.Show(AppServices.F("NotifyNewTitle", added.Count), names + "\n" + AppServices.T("NotifyNewHint"));
        }
        return added.Count;
    }

    private void Absorb() => _detector.Check();   // the user is looking at the app: nothing to announce

    public void Dispose()
    {
        _s.SettingsChanged -= Apply;
        _s.SnapshotChanged -= Absorb;
        _watcher?.Dispose(); _watcher = null;
    }
}
