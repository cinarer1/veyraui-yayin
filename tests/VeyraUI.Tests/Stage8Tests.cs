using System.Text.RegularExpressions;
using VeyraUI.Core;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.Updates;
using VeyraUI.Presentation.ViewModels;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage8Tests
{
    private sealed class Fake : IUpdateService
    {
        public UpdateSupport Support { get; init; } = UpdateSupport.Ready;
        public string CurrentVersion => "0.1.0";
        public string? Newer = "0.2.0";
        public Exception? Fails;
        public int Downloads, Applied;
        public readonly List<int> Seen = new();
        public Func<int>? Percent;
        public Task<string?> CheckAsync() => Fails != null ? Task.FromException<string?>(Fails) : Task.FromResult(Newer);
        public Task DownloadAsync(Action<int> progress)
        {
            Downloads++;
            foreach (var p in new[] { 10, 50, 100 }) { progress(p); if (Percent != null) Seen.Add(Percent()); }
            return Task.CompletedTask;
        }
        public void ApplyAfterExit() => Applied++;
    }

    private sealed class Ui : IDialogService, IFilePicker, IShellService
    {
        public bool Answer = true;
        public Task<bool> ShowAsync(DialogViewModel d) => Task.FromResult(Answer);
        public string? PickFile(string title, string filter) => null;
        public string? PickSaveFile(string title, string filter, string suggestedName) => null;
        public void OpenFolder(string path) { }
    }

    private static void With(Fake service, Action<UpdateViewModel, Ui, Func<int>> body)
    {
        using var env = DemoEnvironment.Create("en");
        var ui = new Ui();
        using var s = new AppServices(env.Backend, new ImmediateDispatcher(), ui, ui, ui) { ToastLifetimeMs = 0 };
        Loc.Instance.SetLanguage("en");
        var quits = 0;
        var vm = new UpdateViewModel(s, service, () => quits++);
        service.Percent = () => vm.Percent;
        body(vm, ui, () => quits);
    }

    private static void Run(Task t) => t.GetAwaiter().GetResult();

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "VeyraUI.slnx"))) return d.FullName;
        throw new Exception("repository root not found");
    }

    public static void Register()
    {
        Add("update: check only finds, download shows real progress, install asks first", () =>
        {
            var f = new Fake();
            With(f, (vm, ui, quits) =>
            {
                True(vm.CheckCommand.CanExecute(null) && !vm.InstallCommand.CanExecute(null));
                Run(vm.CheckCommand.ExecuteAsync());
                Eq(UpdateState.Available, vm.State);
                Eq(0, f.Downloads, "nothing downloaded without a click");
                Run(vm.DownloadCommand.ExecuteAsync());
                Eq("10,50,100", string.Join(",", f.Seen));
                Eq(UpdateState.Ready, vm.State);
                Eq(0, f.Applied);
                ui.Answer = false; Run(vm.InstallCommand.ExecuteAsync());
                Eq(0, f.Applied); Eq(0, quits());
                ui.Answer = true; Run(vm.InstallCommand.ExecuteAsync());
                Eq(1, f.Applied); Eq(1, quits());
            });
        });

        Add("update: up to date, errors and unsupported builds", () =>
        {
            With(new Fake { Newer = null }, (vm, _, _) => { Run(vm.CheckCommand.ExecuteAsync()); Eq(UpdateState.UpToDate, vm.State); });
            With(new Fake { Fails = new IOException("offline") }, (vm, _, _) =>
            {
                Run(vm.CheckCommand.ExecuteAsync());
                True(vm.State == UpdateState.Failed && vm.StatusText.Contains("offline") && vm.CheckCommand.CanExecute(null));
            });
            With(new Fake { Fails = new IOException("offline") }, (vm, _, _) =>
            {
                Eq(null, vm.CheckQuietlyAsync().GetAwaiter().GetResult());
                Eq(UpdateState.Idle, vm.State, "a failed start-up check stays quiet");
            });
            With(new Fake { Support = UpdateSupport.NoSource }, (vm, _, _) =>
            {
                True(!vm.CheckCommand.CanExecute(null));
                Eq(Strings.En["UpdateNoSource"], vm.StatusText);
                Loc.Instance.SetLanguage("tr");
                Eq(Strings.Tr["UpdateNoSource"], vm.StatusText);
            });
        });

        Add("packaging: uninstall can never delete user data, and both tool versions match", () =>
        {
            var root = Root();
            string Read(string p) => File.ReadAllText(Path.Combine(root, p));
            var dataFolder = Path.GetFileName(Path.GetDirectoryName(VeyraUIPaths.ForLocalAppData().Root))!;
            foreach (var script in new[] { "tools/dev/Build-Windows.ps1", "tools/dev/update-test.cmd" })
                foreach (Match m in Regex.Matches(Read(script), @"--packId (\S+)"))
                    True(!m.Groups[1].Value.Equals(dataFolder, StringComparison.OrdinalIgnoreCase), script + " packId equals the data folder");
            var library = Regex.Match(Read("src/VeyraUI.App/VeyraUI.App.csproj"), "Include=\"Velopack\" Version=\"([^\"]+)\"").Groups[1].Value;
            foreach (var script in new[] { "tools/dev/Build-Windows.ps1", "tools/dev/update-test.cmd" })
                True(Read(script).Contains($"install vpk --version {library} "), script + " vpk version");
            True(Read("src/VeyraUI.App/Program.cs").Contains("SetAutoApplyOnStartup(false)"), "updates must not install by themselves");
        });
    }
}
