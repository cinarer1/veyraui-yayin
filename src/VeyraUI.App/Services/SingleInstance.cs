using System.Runtime.InteropServices;
using System.Threading;

namespace VeyraUI.App.Services;

/// <summary>Keeps one running VeyraUI per Windows session; a second start wakes the first.</summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle show) { _mutex = mutex; _show = show; }

    /// <summary>Null when another instance already runs.</summary>
    public static SingleInstance? TryAcquire(bool signalOther)
    {
        var mutex = new Mutex(true, @"Local\VeyraUI.Instance", out var first);
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\VeyraUI.Show");
        if (first) return new SingleInstance(mutex, show);
        if (signalOther) { AllowSetForegroundWindow(-1); show.Set(); }
        show.Dispose(); mutex.Dispose();
        return null;
    }

    public void OnSignal(Action action)
        => _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        _show.Dispose(); _mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
