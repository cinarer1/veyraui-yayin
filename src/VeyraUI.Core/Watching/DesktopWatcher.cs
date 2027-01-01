namespace VeyraUI.Core.Watching;

/// <summary>
/// Signals "the desktop may have changed": shortly after a shortcut appears (bursts are merged)
/// and also at a fixed interval, in case the file system missed an event.
/// </summary>
public sealed class DesktopWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _debounce, _periodic;
    private volatile bool _disposed;

    public DesktopWatcher(IEnumerable<string> folders, TimeSpan debounce, TimeSpan interval, Action changed)
    {
        void Raise(object? _) { if (!_disposed) changed(); }
        _debounce = new Timer(Raise);
        _periodic = new Timer(Raise, null, interval, interval);
        void Touch() { try { _debounce.Change(debounce, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { } }

        foreach (var folder in folders)
        {
            try
            {
                var w = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
                w.Created += (_, e) => { if (NewShortcutDetector.IsShortcut(e.FullPath)) Touch(); };
                w.Renamed += (_, e) => { if (NewShortcutDetector.IsShortcut(e.FullPath)) Touch(); };
                w.Error += (_, _) => Touch();
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { }   // the timer still covers it
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var w in _watchers) w.Dispose();
        _debounce.Dispose(); _periodic.Dispose();
    }
}
