using VeyraUI.Core.Privacy;
using VeyraUI.Core.Reporting;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.Rules;
using VeyraUI.Presentation.ViewModels;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class Stage10Tests
{
    private static readonly Redactor Red = new(true, @"C:\Users\Jane", "Jane");
    private static readonly ReportDiagnostics Diag = new("en", new Dictionary<string, string>(), new Dictionary<string, int>(),
        [@"IOException: Access to the path 'C:\Users\Jane\Desktop\Bank Login.lnk' is denied. D:\Secret Folder\x.db"]);

    private static string Build(string text, string? email = null, bool diagnostics = true, ReportDiagnostics? d = null)
        => BugReport.Build(new(text, email, diagnostics), d ?? Diag, "0.1.0", "Windows", Red, Guid.Empty, DateTimeOffset.UnixEpoch);

    private sealed class Sender : IReportSender
    {
        public bool Works = true;
        public readonly List<string> Sent = new();
        public Task<bool> SendAsync(string url, string json) { Sent.Add(json); return Task.FromResult(Works); }
    }

    private sealed class Ui : IDialogService, IFilePicker, IShellService
    {
        public bool Send = true;
        public string? SaveTo;
        public string Preview = "";
        public Task<bool> ShowAsync(DialogViewModel d)
        {
            if (d is ReportDialogViewModel r) { r.Description = "It stopped when I clicked apply."; return Task.FromResult(r.CanConfirm); }
            if (d is ConfirmDialogViewModel c) Preview = string.Join("\n", c.Lines);
            return Task.FromResult(Send);
        }
        public string? PickFile(string title, string filter) => null;
        public string? PickSaveFile(string title, string filter, string suggestedName) => SaveTo;
        public void OpenFolder(string path) { }
    }

    public static void Register()
    {
        Add("report: paths, shortcut names, e-mail addresses and the user name are removed", () =>
        {
            var json = Build(@"Jane here, mail me at jane.doe@example.com, file C:\Users\Jane\Desktop\My Diary.lnk and Holiday Plan.url failed");
            foreach (var secret in new[] { "Jane", "jane.doe", "Diary", "Holiday", "Bank Login", "Secret Folder" })
                True(!json.Contains(secret, StringComparison.OrdinalIgnoreCase), secret + " leaked: " + json);
            True(json.Contains("IOException"));
        });

        Add("report: contact address only if typed; diagnostics only if ticked; size is capped", () =>
        {
            True(Build("something broke here", "me@example.com").Contains("me@example.com"));
            True(!Build("something broke here", diagnostics: false).Contains("IOException"));
            True(BugReport.IsValidEmail("") && BugReport.IsValidEmail("a@b.co") && !BugReport.IsValidEmail("not an address") && !BugReport.IsValidEmail("x a@b.co"));
            var huge = Diag with { Errors = Enumerable.Repeat(new string('e', 20_000), 10).ToList() };
            True(System.Text.Encoding.UTF8.GetByteCount(Build(new string('a', 9000), d: huge)) <= BugReport.MaxBytes);
        });

        Add("ui report: nothing leaves without a yes; a failed send can be saved; no address means file only", () =>
        {
            using var env = DemoEnvironment.Create("en");
            var ui = new Ui();
            using var s = new AppServices(env.Backend, new ImmediateDispatcher(), ui, ui, ui) { ToastLifetimeMs = 0 };
            Loc.Instance.SetLanguage("en");
            var sender = new Sender();
            var vm = new SettingsViewModel(s) { ReportSender = sender };
            void Report() => vm.ReportCommand.ExecuteAsync().GetAwaiter().GetResult();

            env.Backend.ReportUrl = "https://script.google.com/macros/s/x/exec";
            ui.Send = false; Report();
            Eq(0, sender.Sent.Count);
            ui.Send = true; Report();
            Eq(1, sender.Sent.Count);
            True(ui.Preview.Contains(sender.Sent[0]), "what was shown is what was sent");

            sender.Works = false; ui.SaveTo = Path.Combine(env.Root, "r.json"); Report();
            True(File.ReadAllText(ui.SaveTo).Contains("clicked apply"));

            env.Backend.ReportUrl = null; File.Delete(ui.SaveTo); Report();
            True(File.Exists(ui.SaveTo) && sender.Sent.Count == 2);
        });
    }
}
