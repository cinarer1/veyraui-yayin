using System.Collections.ObjectModel;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Presentation.ViewModels;

/// <summary>First-run assistant: language/theme → folder layout (with a live preview) → what was found → finish. Nothing is moved here.</summary>
public sealed class WizardViewModel : ObservableObject
{
    public const int LastStep = 3;
    private readonly AppServices _s;
    private readonly Func<Task> _finished;
    private readonly IDisposable _languageSubscription;
    private int _step, _layout;
    private bool _createNow, _skipped;
    private string _launcherFolder = "";

    /// <summary>Optional; empty means "ask me later". Example: Games/Launchers.</summary>
    public string LauncherFolder { get => _launcherFolder; set => Set(ref _launcherFolder, value); }

    public WizardViewModel(AppServices s, Func<Task> finished)
    {
        _s = s; _finished = finished;
        NextCommand = new RelayCommand(() => Step = Math.Min(Step + 1, LastStep), () => _step < LastStep);
        BackCommand = new RelayCommand(() => Step = Math.Max(Step - 1, 0), () => _step > 0);
        FinishCommand = new AsyncRelayCommand(FinishAsync, null, s.ReportError);
        SkipCommand = new AsyncRelayCommand(async () => { _skipped = true; _layout = 1; await FinishAsync(); }, null, s.ReportError);
        _languageSubscription = s.OnLanguageChanged(() => { LoadPreview(); LoadSummary(); });
        LoadPreview(); LoadSummary();
    }

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public AsyncRelayCommand FinishCommand { get; }
    public AsyncRelayCommand SkipCommand { get; }
    public ObservableCollection<string> PreviewLines { get; } = new();
    public ObservableCollection<string> SummaryLines { get; } = new();

    public int Step
    {
        get => _step;
        set { if (Set(ref _step, value)) { foreach (var n in new[] { nameof(IsWelcome), nameof(IsLayout), nameof(IsFound), nameof(IsFinish), nameof(IsLast), nameof(IsNotLast), nameof(StepText) }) Raise(n); NextCommand.RaiseCanExecuteChanged(); BackCommand.RaiseCanExecuteChanged(); if (value == 2) LoadSummary(); } }
    }
    public bool IsWelcome => _step == 0;
    public bool IsLayout => _step == 1;
    public bool IsFound => _step == 2;
    public bool IsFinish => _step == 3;
    public bool IsLast => _step == LastStep;
    public bool IsNotLast => _step < LastStep;
    public string StepText => AppServices.F("WizardStepOf", _step + 1, LastStep + 1);

    /// <summary>0 = suggested layout, 1 = start empty.</summary>
    public int LayoutChoice { get => _layout; set { if (Set(ref _layout, value)) { LoadPreview(); Raise(nameof(IsSuggested)); } } }
    public bool IsSuggested => _layout == 0;
    public bool CreateFoldersNow { get => _createNow; set => Set(ref _createNow, value); }

    // language and theme are applied immediately, so the wizard itself switches language while you choose
    public int LanguageIndex { get => _s.Settings.Language switch { "tr" => 1, "en" => 2, _ => 0 }; set { _s.ApplySettings(_s.Settings with { Language = value switch { 1 => "tr", 2 => "en", _ => "auto" } }); Raise(); LoadPreview(); } }
    public int ThemeIndex { get => (int)_s.Settings.Theme; set { _s.ApplySettings(_s.Settings with { Theme = (Core.Settings.ThemeMode)Math.Clamp(value, 0, 3) }); Raise(); } }

    private FolderTemplate Template() => FolderTemplates.Default(_s.Backend.ResolveLanguage() == "tr");

    private void LoadPreview()
    {
        PreviewLines.Clear();
        if (_layout != 0) { PreviewLines.Add(AppServices.T("WizardEmptyNote")); return; }
        foreach (var item in _s.Backend.Folders.PreviewTemplate(Template()))
        {
            var parts = item.Path.Split('/');
            PreviewLines.Add(new string(' ', (parts.Length - 1) * 3) + (parts.Length > 1 ? "└ " : "") + parts[^1]);
        }
    }

    private void LoadSummary()
    {
        SummaryLines.Clear();
        var snap = _s.Snapshot;
        if (snap == null) { SummaryLines.Add(AppServices.T("WizardNoScan")); return; }
        var known = snap.Results.Count(r => !r.Result.IsUnknown);
        SummaryLines.Add(AppServices.F("WizardFoundShortcuts", snap.Results.Count));
        SummaryLines.Add(AppServices.F("WizardFoundRecognised", known));
        SummaryLines.Add(AppServices.F("WizardFoundGames", snap.Results.Count(r => r.Result.Kind == EntryKind.Game && !r.Result.IsUnknown)));
        SummaryLines.Add(AppServices.F("WizardFoundUnknown", snap.Results.Count(r => r.Result.IsUnknown)));
        SummaryLines.Add(AppServices.T("WizardNothingMoved"));
    }

    private async Task FinishAsync()
    {
        if (_layout == 0) await _s.RunBusyAsync("BusyFolders", () => _s.Backend.ApplyTemplate(Template()));
        if (!_skipped && !string.IsNullOrWhiteSpace(_launcherFolder)) _s.Backend.BindLaunchers(_launcherFolder);
        if (_layout == 0)
        {
            if (_createNow) await _s.RunBusyAsync("BusyFolders", () => _s.Backend.Materialize());
        }
        _s.ApplySettings(_s.Settings with { FirstRunCompleted = true });
        await _s.RefreshAsync();
        _s.NotifyKey("ToastWelcomeDone", ToastKind.Success);
        _languageSubscription.Dispose();
        await _finished();
    }
}
