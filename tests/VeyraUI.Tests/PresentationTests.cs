using System.Text.RegularExpressions;
using VeyraUI.Core.Settings;
using VeyraUI.Presentation;
using VeyraUI.Presentation.Demo;
using VeyraUI.Presentation.ViewModels;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class PresentationTests
{
    private sealed class FakeDialogs : IDialogService
    {
        public readonly List<DialogViewModel> Shown = new();
        public Func<DialogViewModel, bool> Answer = _ => true;
        public Task<bool> ShowAsync(DialogViewModel d) { Shown.Add(d); return Task.FromResult(Answer(d)); }
    }

    private sealed class FakeShell : IShellService, IFilePicker
    {
        public string? Opened, Picked;
        public void OpenFolder(string path) => Opened = path;
        public string? PickFile(string title, string filter) => Picked;
        public string? SaveTo;
        public string? PickSaveFile(string title, string filter, string suggestedName) => SaveTo;
    }

    /// <summary>A demo PC plus the whole view model tree, with scripted dialogs.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly DemoEnvironment Env;
        public readonly FakeDialogs Dialogs = new();
        public readonly FakeShell Shell = new();
        public readonly AppServices S;
        public readonly MainViewModel Main;

        public Rig(string language = "en", bool template = false)
        {
            Env = DemoEnvironment.Create(language);
            S = new AppServices(Env.Backend, new ImmediateDispatcher(), Dialogs, Shell, Shell) { ToastLifetimeMs = 0 };
            Loc.Instance.SetLanguage(language);
            Main = new MainViewModel(S);
            if (template) Env.Backend.ApplyTemplate(Core.Folders.FolderTemplates.Default(language == "tr"));
            Run(S.RefreshAsync());
        }

        public string[] LooseFiles() => Directory.GetFiles(Env.Desktop).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
        public bool HasError => S.Toasts.Any(t => t.Kind == ToastKind.Error);
        public void Dispose() { S.Dispose(); Env.Dispose(); }
    }

    private static void Run(Task t) => t.GetAwaiter().GetResult();

    private static FolderNodeViewModel Node(IEnumerable<FolderNodeViewModel> nodes, string name)
        => All(nodes).First(n => n.Name == name);
    private static IEnumerable<FolderNodeViewModel> All(IEnumerable<FolderNodeViewModel> nodes)
        => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));

    private static Func<DialogViewModel, bool> Typing(string text) => d => { ((PromptDialogViewModel)d).Text = text; return true; };

    public static void Register()
    {
        Add("ui organize: prepare suggested folders without moving shortcuts", () =>
        {
            using var r = new Rig();
            var before = r.LooseFiles();
            var organize = r.Main.Organize;
            True(!organize.HasFolders && organize.PrepareTemplateCommand.CanExecute(null));
            r.Dialogs.Answer = _ => false;
            Run(organize.PrepareTemplateCommand.ExecuteAsync());
            True(!organize.HasFolders, "cancel leaves the layout empty");
            r.Dialogs.Answer = _ => true;
            Run(organize.PrepareTemplateCommand.ExecuteAsync());
            True(organize.HasFolders && organize.HasPlan, "suggestions appear after preparing the layout");
            True(!organize.PrepareTemplateCommand.CanExecute(null));
            Eq(string.Join("|", before), string.Join("|", r.LooseFiles()), "shortcuts remain in place");
        });

        Add("ui strings: TR and EN have the same keys, the same placeholders and no empty text", () =>
        {
            Eq("", string.Join(",", Strings.Tr.Keys.Except(Strings.En.Keys).Concat(Strings.En.Keys.Except(Strings.Tr.Keys))));
            foreach (var key in Strings.En.Keys)
            {
                static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Distinct().Order());
                Eq(Holes(Strings.En[key]), Holes(Strings.Tr[key]), key);
                True(Strings.En[key].Trim().Length > 0 && Strings.Tr[key].Trim().Length > 0, "empty: " + key);
            }
        });

        Add("ui strings: every enum-based key exists", () =>
        {
            var keys = Enum.GetNames<Core.Planning.SkipReason>().Select(n => "Skip_" + n)
                .Concat(Enum.GetNames<Core.Recognition.EntryKind>().Select(n => "Kind_" + n))
                .Concat(Enum.GetNames<Core.VeyraUIError>().Select(n => "Err_" + n))
                .Concat(Enum.GetNames<Core.Recognition.ConfidenceLevel>().Select(n => "Level" + n));
            Eq("", string.Join(",", keys.Where(k => !Strings.En.ContainsKey(k) || !Strings.Tr.ContainsKey(k))));
        });

        Add("ui main: navigation titles and overview follow the language", () =>
        {
            using var r = new Rig("en");
            Run(r.Main.NavigateAsync("overview"));
            Eq("Overview", r.Main.NavItems[0].Title);
            True(r.Main.Overview.Total > 20, "demo desktop scanned");
            Loc.Instance.SetLanguage("tr");
            Eq("Genel Bakış", r.Main.NavItems[0].Title);
            Eq("Toplam kısayol", r.Main.Overview.Stats[1].Label);
        });

        Add("ui wizard: steps, live language, suggested layout, nothing moves", () =>
        {
            using var r = new Rig("en");
            var before = r.LooseFiles();
            var done = false;
            var w = new WizardViewModel(r.S, () => { done = true; return Task.CompletedTask; });
            True(w.IsWelcome && !w.BackCommand.CanExecute(null));
            w.LanguageIndex = 1;
            Eq("Adım 1 / 4", w.StepText);
            w.NextCommand.Execute(null);
            True(w.IsLayout && w.PreviewLines.Count > 1, "preview");
            w.LayoutChoice = 1;
            Eq(Strings.Tr["WizardEmptyNote"], w.PreviewLines.Single());
            w.LayoutChoice = 0;
            w.NextCommand.Execute(null);
            True(w.IsFound && w.SummaryLines.Contains(Strings.Tr["WizardNothingMoved"]));
            w.NextCommand.Execute(null);
            True(w.IsLast && !w.NextCommand.CanExecute(null));
            Run(w.FinishCommand.ExecuteAsync());
            True(done && r.S.Settings.FirstRunCompleted && !r.HasError);
            True(r.Env.Backend.GetFolderTree().Count > 0, "layout stored");
            Eq(string.Join(",", before), string.Join(",", r.LooseFiles()));
        });

        Add("ui wizard: skip finishes without creating folders", () =>
        {
            using var r = new Rig();
            var w = new WizardViewModel(r.S, () => Task.CompletedTask);
            Run(w.SkipCommand.ExecuteAsync());
            True(r.S.Settings.FirstRunCompleted);
            Eq(0, r.Env.Backend.GetFolderTree().Count);
        });

        Add("ui organize: cancelling the confirmation moves nothing", () =>
        {
            using var r = new Rig(template: true);
            var o = r.Main.Organize;
            var before = r.LooseFiles();
            True(o.HasPlan && o.SelectedCount > 0);
            r.Dialogs.Answer = _ => false;
            Run(o.ApplyCommand.ExecuteAsync());
            Eq(1, r.Dialogs.Shown.Count);
            Eq(string.Join(",", before), string.Join(",", r.LooseFiles()));
            Eq(0, r.Env.Backend.History().Count);
        });

        Add("ui organize: apply moves only the selected groups, undo brings them back", () =>
        {
            using var r = new Rig(template: true);
            var o = r.Main.Organize;
            var before = r.LooseFiles();
            var skipped = o.Groups[0];
            skipped.IsSelected = false;
            var expected = o.SelectedCount;
            True(expected > 0);
            Run(o.ApplyCommand.ExecuteAsync());
            True(!r.HasError, "no error toast");
            Eq(before.Length - expected, r.LooseFiles().Length, "moved");
            foreach (var m in skipped.Moves) True(r.LooseFiles().Contains(m.FileName), "unselected stayed: " + m.FileName);
            True(o.History.Count > 0 && o.History[0].CanUndo);
            Run(o.History[0].UndoCommand.ExecuteAsync());
            True(!r.HasError);
            Eq(string.Join(",", before), string.Join(",", r.LooseFiles()));
        });

        Add("ui organize: select none disables apply, reasons are translated", () =>
        {
            using var r = new Rig("tr", template: true);
            var o = r.Main.Organize;
            foreach (var row in o.Groups.SelectMany(g => g.Moves))
                True(!Regex.IsMatch(row.ReasonText, "^(platform|publisher|category|app):|folder|launcher|demo "), "untranslated: " + row.ReasonText);
            o.SelectAllCommand.Execute("False");
            Eq(0, o.SelectedCount);
            True(!o.ApplyCommand.CanExecute(null));
            o.SelectAllCommand.Execute("True");
            True(o.ApplyCommand.CanExecute(null));
        });

        Add("ui teach: saving the dialog removes the item from the attention list; cancel keeps it", () =>
        {
            using var r = new Rig(template: true);
            var o = r.Main.Organize;
            var before = r.LooseFiles();
            var item = o.Attention.First(a => a.FileName == "My Tool.lnk");
            r.Dialogs.Answer = _ => false;
            Run(item.TeachCommand.ExecuteAsync());
            Eq(0, r.Env.Backend.TaughtRules().Count);

            r.Dialogs.Answer = d =>
            {
                var t = (TeachDialogViewModel)d;
                t.AppName = "My Tool"; t.PublisherName = "Me";
                t.SelectedFolder = t.FolderOptions.First(f => f.Value != null);
                True(t.CanConfirm);
                return true;
            };
            Run(o.Attention.First(a => a.FileName == "My Tool.lnk").TeachCommand.ExecuteAsync());
            Eq(1, r.Env.Backend.TaughtRules().Count);
            True(!r.HasError && o.Attention.All(a => a.FileName != "My Tool.lnk"));
            True(o.Groups.SelectMany(g => g.Moves).Any(m => m.FileName == "My Tool.lnk"), "now planned");
            Eq(string.Join(",", before), string.Join(",", r.LooseFiles()), "teaching moves nothing");
        });

        Add("ui categories: add, subfolder, rename, reorder, drag a folder, delete", () =>
        {
            using var r = new Rig();
            var c = r.Main.Categories;
            c.Reload();
            r.Dialogs.Answer = Typing("Alpha"); Run(c.AddRootCommand.ExecuteAsync());
            r.Dialogs.Answer = Typing("Beta"); Run(c.AddRootCommand.ExecuteAsync());
            Node(c.Roots, "Alpha").IsSelected = true;
            r.Dialogs.Answer = Typing("Child"); Run(c.AddChildCommand.ExecuteAsync());
            Eq("Alpha/Child", c.SelectedFolder!.PathText);
            r.Dialogs.Answer = Typing("Kid"); Run(c.RenameCommand.ExecuteAsync());
            Eq("Alpha/Kid", c.SelectedFolder!.PathText);
            Node(c.Roots, "Beta").IsSelected = true;
            Run(c.MoveUpCommand.ExecuteAsync());
            Eq("Beta,Alpha", string.Join(",", c.Roots.Select(n => n.Name)));
            Run(c.MoveDownCommand.ExecuteAsync());
            Eq("Alpha,Beta", string.Join(",", c.Roots.Select(n => n.Name)));
            Run(c.MoveFolderAsync(Node(c.Roots, "Kid").Id, Node(c.Roots, "Beta").Id));
            Eq("Beta/Kid", Node(c.Roots, "Kid").PathText);
            Node(c.Roots, "Alpha").IsSelected = true;
            r.Dialogs.Answer = _ => true; Run(c.DeleteCommand.ExecuteAsync());
            Eq("Beta", string.Join(",", c.Roots.Select(n => n.Name)));
            True(!r.HasError);
        });

        Add("ui categories: duplicate name and cycle become error toasts", () =>
        {
            using var r = new Rig();
            var c = r.Main.Categories;
            r.Dialogs.Answer = Typing("Alpha");
            Run(c.AddRootCommand.ExecuteAsync());
            Run(c.AddRootCommand.ExecuteAsync());
            Eq(Strings.En["Err_DuplicateName"], r.S.Toasts.Last().Text);
            var id = c.Roots.Single().Id;
            Run(c.MoveFolderAsync(id, id));
            Eq(Strings.En["Err_CycleDetected"], r.S.Toasts.Last().Text);
        });

        Add("ui categories: dropping shortcuts asks first, then moves them", () =>
        {
            using var r = new Rig();
            var c = r.Main.Categories;
            r.Dialogs.Answer = Typing("Alpha");
            Run(c.AddRootCommand.ExecuteAsync());
            var item = c.LooseShortcuts.First(x => !x.IsShared);
            var folder = c.Roots.Single().Id;
            r.Dialogs.Answer = _ => false;
            Run(c.DropShortcutsAsync([item.Id], folder));
            True(r.LooseFiles().Contains(item.FileName), "cancel keeps the file");
            r.Dialogs.Answer = _ => true;
            Run(c.DropShortcutsAsync([item.Id], folder));
            True(!r.LooseFiles().Contains(item.FileName) && File.Exists(Path.Combine(r.Env.Desktop, "Alpha", item.FileName)));
            True(!r.HasError);
        });

        Add("ui categories: logo pick shows the right message for a good, broken and SVG file", () =>
        {
            using var r = new Rig();
            var c = r.Main.Categories;
            r.Dialogs.Answer = Typing("Alpha");
            Run(c.AddRootCommand.ExecuteAsync());
            string Pick(string name, byte[] bytes)
            {
                r.Shell.Picked = Path.Combine(r.Env.Root, name);
                File.WriteAllBytes(r.Shell.Picked, bytes);
                Run(c.SetLogoCommand.ExecuteAsync());
                return r.S.Toasts.Last().Text;
            }
            Eq(Strings.En["ErrImage"], Pick("bad.png", [1, 2, 3]));
            Eq(Strings.En["ErrSvg"], Pick("x.svg", "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()));
            Eq(Strings.En["ToastLogoStored"], Pick("ok.png", Core.Icons.TestIcon.RenderPng(64, (200, 0, 0), (0, 0, 200))));
            True(c.SelectedFolder!.HasLogo && c.ClearLogoCommand.CanExecute(null));
        });

        Add("ui settings: language and theme apply at once and are stored", () =>
        {
            using var r = new Rig("en");
            var s = r.Main.Settings;
            var seen = new List<AppSettings>();
            r.S.SettingsChanged += seen.Add;
            s.LanguageIndex = 1;
            True(SpinWait.SpinUntil(() => r.S.Snapshot?.Language == "tr" && !r.S.IsBusy, 10_000), "rescanned in the new language");
            Eq("tr", Loc.Instance.Language);
            Eq("tr", r.Env.Backend.LoadSettings().Language);
            s.ThemeIndex = 2;
            Eq(2, (int)r.Env.Backend.LoadSettings().Theme);
            s.ThemeIndex = 2;
            Eq(2, seen.Count, "unchanged value does not notify");
            s.ThemeIndex = 3;
            Eq(Core.Settings.ThemeMode.Aurora, r.Env.Backend.LoadSettings().Theme);
            s.ScanIntervalMinutes = 1;
            Eq(5, s.ScanIntervalMinutes);
        });

        Add("ui settings: backup can be created and restored without overwriting", () =>
        {
            using var r = new Rig();
            var s = r.Main.Settings;
            Run(s.CreateBackupCommand.ExecuteAsync());
            Eq(1, s.Backups.Count);
            var victim = Path.Combine(r.Env.Desktop, "Word.lnk");
            var kept = Path.Combine(r.Env.Desktop, "Spotify.lnk");
            File.Delete(victim);
            File.WriteAllText(kept, "changed");
            Run(s.Backups[0].RestoreCommand.ExecuteAsync());
            True(File.Exists(victim), "restored");
            Eq("changed", File.ReadAllText(kept));
            s.OpenDataFolderCommand.Execute(null);
            Eq(r.Env.Backend.Paths.Root, r.Shell.Opened);
        });

        Add("ui platforms: tables are filled and the app filter narrows them", () =>
        {
            using var r = new Rig();
            var p = r.Main.Platforms;
            Run(p.OnShownAsync());
            True(p.PlatformRows.Count > 0 && p.PublisherRows.Count > 0 && p.AppRows.Count > 20);
            p.Filter = "spotify";
            Eq(1, p.AppRows.Count);
        });

        Add("ui editor: add, rename, delete with confirmation; platform notes are translated", () =>
        {
            using var r = new Rig("tr");
            var p = r.Main.Platforms;
            Run(p.OnShownAsync());
            True(p.PlatformRows.All(x => x.Detail is not ("presence only" or "registry" or "not found") && !x.Detail.StartsWith("launcher ")), "english note");
            p.SelectedTab = 4;
            True(p.IsEditorTab);
            r.Dialogs.Answer = Typing("Acme"); Run(p.AddEntityCommand.ExecuteAsync());
            r.Dialogs.Answer = Typing("Acme 2"); Run(p.Entities.Single().RenameCommand.ExecuteAsync());
            Eq("Acme 2", p.Entities.Single().Name);
            r.Dialogs.Answer = _ => false; Run(p.Entities.Single().DeleteCommand.ExecuteAsync());
            Eq(1, p.Entities.Count);
            r.Dialogs.Answer = _ => true; Run(p.Entities.Single().DeleteCommand.ExecuteAsync());
            Eq(0, p.Entities.Count);
            True(!r.HasError);
        });

        Add("ui sharing: export and import ask first; a bad file becomes a toast", () =>
        {
            using var r = new Rig(template: true);
            var p = r.Main.Platforms;
            var file = Path.Combine(r.Env.Root, "rules.json");
            File.WriteAllText(file, "{\"format\":\"veyraui-rules\",\"version\":1,\"rules\":[{\"app\":\"Shared\",\"field\":\"exeName\",\"op\":\"equals\",\"value\":\"zzz.exe\"}]}");
            r.Shell.Picked = file;
            r.Dialogs.Answer = _ => false; Run(p.ImportRulesCommand.ExecuteAsync());
            Eq(0, r.Env.Backend.TaughtRules().Count);
            r.Dialogs.Answer = _ => true; Run(p.ImportRulesCommand.ExecuteAsync());
            Eq(1, r.Env.Backend.TaughtRules().Count);
            r.Shell.SaveTo = Path.Combine(r.Env.Root, "out.json");
            r.Dialogs.Answer = _ => false; Run(p.ExportRulesCommand.ExecuteAsync());
            True(!File.Exists(r.Shell.SaveTo), "cancelled export wrote a file");
            r.Dialogs.Answer = _ => true; Run(p.ExportRulesCommand.ExecuteAsync());
            True(File.ReadAllText(r.Shell.SaveTo).Contains("zzz.exe") && !r.HasError);
            File.WriteAllText(file, "not json"); Run(p.ImportRulesCommand.ExecuteAsync());
            Eq(Strings.En["Err_InvalidRuleFile"], r.S.Toasts.Last().Text);
        });

        Add("ui wizard: a launcher folder is remembered; skipping remembers nothing", () =>
        {
            using var r = new Rig();
            var w = new WizardViewModel(r.S, () => Task.CompletedTask) { LauncherFolder = "Games/Launchers", LayoutChoice = 1 };
            Run(w.FinishCommand.ExecuteAsync());
            Eq(1, r.Env.Backend.Store.FolderBindings.List().Count);
            using var r2 = new Rig();
            var skip = new WizardViewModel(r2.S, () => Task.CompletedTask) { LauncherFolder = "Games/Launchers" };
            Run(skip.SkipCommand.ExecuteAsync());
            Eq(0, r2.Env.Backend.Store.FolderBindings.List().Count);
        });

        Add("ui teach: a typed folder is created in the list and used", () =>
        {
            using var r = new Rig();
            r.Dialogs.Answer = d => { ((TeachDialogViewModel)d).NewFolderPath = "New/Sub"; return true; };
            Run(r.Main.Organize.Attention.First(a => a.FileName == "My Tool.lnk").TeachCommand.ExecuteAsync());
            True(r.Env.Backend.Folders.FindByPath(["New", "Sub"]) != null && !r.HasError);
            True(!Directory.Exists(Path.Combine(r.Env.Desktop, "New")), "nothing on disk");
        });

        Add("ui settings: export and import of the archive, import asks first", () =>
        {
            using var r = new Rig(template: true);
            var s = r.Main.Settings;
            r.Shell.SaveTo = Path.Combine(r.Env.Root, "a.zip");
            Run(s.ExportSettingsCommand.ExecuteAsync());
            using var other = new Rig();
            other.Shell.Picked = r.Shell.SaveTo;
            other.Dialogs.Answer = _ => false;
            Run(other.Main.Settings.ImportSettingsCommand.ExecuteAsync());
            Eq(0, other.Env.Backend.GetFolderTree().Count);
            other.Dialogs.Answer = _ => true;
            Run(other.Main.Settings.ImportSettingsCommand.ExecuteAsync());
            True(other.Env.Backend.GetFolderTree().Count > 0 && !other.HasError);
        });

        Add("ui toasts: removed after their lifetime or when dismissed", () =>
        {
            using var r = new Rig();
            r.S.Notify("stays");
            r.S.Toasts.Single().DismissCommand.Execute(null);
            Eq(0, r.S.Toasts.Count);
            r.S.ToastLifetimeMs = 20;
            r.S.Notify("expires");
            True(SpinWait.SpinUntil(() => r.S.Toasts.Count == 0, 5_000), "toast did not expire");
        });

        Add("ui errors: an exception inside a command becomes a toast", () =>
        {
            using var r = new Rig();
            var cmd = new AsyncRelayCommand(() => throw new IOException("disk gone"), null, r.S.ReportError);
            Run(cmd.ExecuteAsync());
            Eq(ToastKind.Error, r.S.Toasts.Single().Kind);
            True(r.S.Toasts.Single().Text.Contains("disk gone") && !cmd.IsRunning);
        });
    }
}
