using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VeyraUI.App.Services;
using VeyraUI.Core.Editing;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Settings;
using VeyraUI.Presentation;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.App;

/// <summary>Collects WPF data-binding errors (a typo in a binding path never throws; it only logs).</summary>
internal sealed class BindingErrorListener : TraceListener
{
    public List<string> Errors { get; } = new();
    private readonly System.Text.StringBuilder _buf = new();
    public override void Write(string? message) => _buf.Append(message);
    public override void WriteLine(string? message) { _buf.Append(message); var m = _buf.ToString(); _buf.Clear(); if (m.Contains("BindingExpression")) Errors.Add(m.Trim()); }
}

/// <summary>
/// "VeyraUI.exe --ui-diag": renders every page, in both themes, to PNG files using demo data (or --real for the real desktop),
/// records binding errors and layout problems, and zips everything so it can be sent back for a visual review.
/// </summary>
internal static class UiDiag
{
    public static async Task RunAsync(MainViewModel vm, AppServices s, string[] args)
    {
        var outDir = Path.Combine(Path.GetTempPath(), "veyraui-ui-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(outDir);
        var listener = new BindingErrorListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

        var report = new List<object>();
        var window = (MainWindow)Application.Current.MainWindow;
        window.Left = -20000; window.Top = 40; window.ShowInTaskbar = false;
        var lang = args.Contains("--en") ? "en" : "tr";
        s.ApplySettings(s.Settings with { Language = lang, FirstRunCompleted = false });

        async Task Settle() { for (var i = 0; i < 3; i++) await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(250); }
        void Save(FrameworkElement el, string name)
        {
            try
            {
                el.UpdateLayout();
                var w = Math.Max(1, (int)Math.Ceiling(el.ActualWidth)); var h = Math.Max(1, (int)Math.Ceiling(el.ActualHeight));
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(el);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using var f = File.Create(Path.Combine(outDir, name + ".png")); enc.Save(f);
                report.Add(new { file = name + ".png", width = w, height = h, ok = true });
            }
            catch (Exception e) { report.Add(new { file = name + ".png", ok = false, error = e.Message }); }
        }

        try
        {
            await s.RefreshAsync();
            foreach (var theme in new[] { ThemeMode.Dark, ThemeMode.Light, ThemeMode.Aurora })
            {
                s.ApplySettings(s.Settings with { Theme = theme });
                var t = theme.ToString().ToLowerInvariant();

                vm.OpenWizard();
                for (var step = 0; step <= WizardViewModel.LastStep; step++) { vm.Wizard!.Step = step; await Settle(); Save(window, $"{t}-wizard-{step + 1}"); }
                vm.CloseWizard();

                if (s.Backend.Store.Folders.List().Count == 0) { s.Backend.ApplyTemplate(FolderTemplates.Default(lang == "tr")); await s.RefreshAsync(); }
                s.Notify(AppServices.T("ToastMoved") == "" ? "demo" : AppServices.F("ToastMoved", 12), ToastKind.Success);
                s.Notify(AppServices.F("ToastMoveProblems", 1, 2), ToastKind.Warning);
                foreach (var nav in vm.NavItems)
                {
                    vm.Selected = nav; await Settle();
                    if (nav.Key == "organize") foreach (var g in vm.Organize.Groups.Take(1)) g.IsExpanded = true;
                    await Settle(); Save(window, $"{t}-{nav.Key}");
                }
                s.Toasts.Clear();

                if (!args.Contains("--real"))
                {
                    if (s.Backend.Entities.List(EntityType.Publisher).Count == 0) s.Backend.Entities.Add(EntityType.Publisher, "Demo Studio");
                    vm.Selected = vm.NavItems.First(n => n.Key == "platforms"); await Settle();
                    vm.Platforms.SelectedTab = 3; await Settle(); Save(window, $"{t}-platforms-rules");
                    vm.Platforms.SelectedTab = 4; await Settle(); Save(window, $"{t}-platforms-editor");
                    vm.Platforms.SelectedTab = 0;
                }

                if (vm.Organize.Attention.FirstOrDefault() is { } a)
                {
                    var dlg = new DialogWindow(new TeachDialogViewModel(s, a.Item)) { Owner = window }; dlg.Left = -20000; dlg.Show(); await Settle(); Save(dlg, $"{t}-dialog-teach"); dlg.Close();
                }
                var confirm = new DialogWindow(new ConfirmDialogViewModel(AppServices.T("ConfirmApplyTitle"),
                    [AppServices.F("ConfirmApplyCount", 12), "  8 Steam  →  Oyunlar/Steam", AppServices.T("ConfirmApplyBackup"), AppServices.T("ConfirmApplyUndo")], AppServices.T("ConfirmApplyButton"), AppServices.T("Cancel")))
                { Owner = window };
                confirm.Left = -20000; confirm.Show(); await Settle(); Save(confirm, $"{t}-dialog-confirm"); confirm.Close();
                var bug = new DialogWindow(new ReportDialogViewModel()) { Owner = window };
                bug.Left = -20000; bug.Show(); await Settle(); Save(bug, $"{t}-dialog-report"); bug.Close();
            }
        }
        catch (Exception e) { report.Add(new { error = e.ToString() }); }

        await File.WriteAllTextAsync(Path.Combine(outDir, "ui-report.json"),
            JsonSerializer.Serialize(new { generated = DateTime.Now, language = lang, bindingErrors = listener.Errors.Distinct().Take(200), screenshots = report }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var zip = Path.Combine(Environment.CurrentDirectory, "veyraui-ui-screens.zip");
        try { if (File.Exists(zip)) File.Delete(zip); ZipFile.CreateFromDirectory(outDir, zip); } catch (IOException) { zip = outDir; }
        MessageBox.Show($"Ekran görüntüleri hazır:\n{zip}\n\nBağlama hatası sayısı: {listener.Errors.Distinct().Count()}", "VeyraUI --ui-diag");
        Application.Current.Shutdown();
    }
}
