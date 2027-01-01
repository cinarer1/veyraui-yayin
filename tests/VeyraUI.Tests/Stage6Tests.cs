using VeyraUI.Core.Watching;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Background;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.ViewModels;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage6Tests
{
    private sealed class Notes : IDesktopNotifier, IStartupRegistration
    {
        public readonly List<(string Title, string Text)> Shown = new();
        public readonly List<bool> Startup = new();
        public void Show(string title, string text) { lock (Shown) Shown.Add((title, text)); }
        public void Set(bool enabled) => Startup.Add(enabled);
    }

    private sealed class NoUi : IDialogService, IFilePicker, IShellService
    {
        public Task<bool> ShowAsync(DialogViewModel d) => Task.FromResult(true);
        public string? PickFile(string title, string filter) => null;
        public string? PickSaveFile(string title, string filter, string suggestedName) => null;
        public void OpenFolder(string path) { }
    }

    private static void Temp(Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("veyraui-watch-").FullName;
        try { body(dir); } finally { Directory.Delete(dir, true); }
    }

    private static void With(Action<DemoEnvironment, AppServices, Notes> body)
    {
        using var env = DemoEnvironment.Create("en");
        var ui = new NoUi();
        using var s = new AppServices(env.Backend, new ImmediateDispatcher(), ui, ui, ui) { ToastLifetimeMs = 0 };
        Loc.Instance.SetLanguage("en");
        body(env, s, new Notes());
    }

    private static string Put(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, "[InternetShortcut]\r\nURL=https://example.com\r\n");
        return path;
    }

    private static string Listing(string dir) => string.Join(",", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));

    public static void Register()
    {
        Add("watch: first look records only; later shortcuts are reported once, also after a restart", () => Temp(dir => Temp(data =>
        {
            var state = Path.Combine(data, "s.json");
            Put(dir, "old.lnk");
            var d = new NewShortcutDetector([dir], state);
            Eq(0, d.Check().Count);
            Put(dir, "new.url"); Put(dir, "note.txt");
            Eq("new.url", string.Join(",", d.Check().Select(Path.GetFileName)));
            Eq(0, d.Check().Count);
            Put(dir, "while-closed.lnk");
            Eq(1, new NewShortcutDetector([dir], state).Check().Count);
        })));

        Add("watch: an unreachable folder or a damaged state file does not flood notifications", () => Temp(dir => Temp(data =>
        {
            var state = Path.Combine(data, "s.json");
            var gone = Path.Combine(dir, "desk");
            Directory.CreateDirectory(gone); Put(gone, "a.lnk");
            var d = new NewShortcutDetector([gone], state);
            d.Check();
            Directory.Move(gone, gone + "-away");
            Eq(0, d.Check().Count);
            Directory.Move(gone + "-away", gone);
            Eq(0, d.Check().Count, "came back");
            File.WriteAllText(state, "{ broken");
            Eq(0, new NewShortcutDetector([gone], state).Check().Count);
        })));

        Add("watch: the file watcher signals a new shortcut", () => Temp(dir =>
        {
            using var seen = new ManualResetEventSlim();
            using var w = new DesktopWatcher([dir, Path.Combine(dir, "missing")], TimeSpan.FromMilliseconds(100), TimeSpan.FromHours(1), seen.Set);
            Put(dir, "x.url");
            True(seen.Wait(10_000), "no signal");
        }));

        Add("background: a new shortcut is announced and nothing is moved", () => With((env, s, notes) =>
        {
            s.ApplySettings(s.Settings with { BackgroundWatch = true });
            using var c = new BackgroundController(s, notes, notes, TimeSpan.FromMilliseconds(100));
            c.Start();
            Eq(0, notes.Shown.Count, "what is already there is not news");
            Put(env.Desktop, "Fresh Game.url");
            var before = Listing(env.Desktop);
            True(SpinWait.SpinUntil(() => { lock (notes.Shown) return notes.Shown.Count > 0; }, 10_000), "no notification");
            True(notes.Shown[0].Text.Contains("Fresh Game"));
            Eq(before, Listing(env.Desktop));
            Eq(0, env.Backend.History().Count);
        }));

        Add("background: notifications off stays silent; watching off stops the watcher", () => With((env, s, notes) =>
        {
            s.ApplySettings(s.Settings with { BackgroundWatch = true, NotificationsEnabled = false });
            using var c = new BackgroundController(s, notes, notes);
            c.Start();
            Put(env.Desktop, "Quiet.url");
            Eq(1, c.Check()); Eq(0, notes.Shown.Count);
            True(c.IsWatching);
            s.ApplySettings(s.Settings with { BackgroundWatch = false });
            True(!c.IsWatching);
            Put(env.Desktop, "While off.url");
            s.ApplySettings(s.Settings with { BackgroundWatch = true, NotificationsEnabled = true });
            Eq(0, c.Check(), "switching on starts from now");
        }));

        Add("background: start with Windows is written only when it changes", () => With((env, s, notes) =>
        {
            using var c = new BackgroundController(s, notes, notes);
            c.Start();
            s.ApplySettings(s.Settings with { StartWithWindows = true });
            s.ApplySettings(s.Settings with { ScanIntervalMinutes = 60 });
            s.ApplySettings(s.Settings with { StartWithWindows = false });
            Eq("False,True,False", string.Join(",", notes.Startup));
        }));
    }
}
