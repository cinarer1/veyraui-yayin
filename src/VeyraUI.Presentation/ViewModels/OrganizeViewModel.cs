using System.Collections.ObjectModel;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;
using VeyraUI.Presentation.Backend;

namespace VeyraUI.Presentation.ViewModels;

public sealed class PlanMoveRow(PlanMove m)
{
    public string FileName { get; } = m.FileName;
    public string ReasonText { get; } = ReasonLocalizer.Localize(m.Reason);
    public string ScoreText { get; } = m.Score.ToString("P0");
    public string LevelText { get; } = ReasonLocalizer.Level(m.Level);
    public string DestText { get; } = string.Join("/", m.DestPath);
}

public sealed class PlanGroupViewModel : ObservableObject
{
    private bool _selected = true, _expanded;
    private readonly Action _changed;

    public PlanGroupViewModel(PlanGroup g, IReadOnlyList<PlanMove> moves, Action changed)
    {
        Label = g.Label; DestText = string.Join("/", g.DestPath); Count = g.Count; _changed = changed;
        Moves = moves.Select(m => new PlanMoveRow(m)).ToList();
    }

    public string Key => Label + "|" + DestText;
    public string Label { get; }
    public string DestText { get; }
    public int Count { get; }
    public IReadOnlyList<PlanMoveRow> Moves { get; }
    public string Title => AppServices.F("GroupTitle", Count, Label);
    public bool IsSelected { get => _selected; set { if (Set(ref _selected, value)) _changed(); } }
    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
}

public sealed class SkippedGroupViewModel(SkipReason reason, IReadOnlyList<PlanSkip> items)
{
    public SkipReason Reason { get; } = reason;
    public string ReasonText { get; } = ReasonLocalizer.Skip(reason);
    public int Count { get; } = items.Count;
    public string FilesText { get; } = string.Join(", ", items.Select(i => i.FileName).Take(6)) + (items.Count > 6 ? " …" : "");
}

public sealed class AttentionItemViewModel
{
    public AttentionItemViewModel(ClassifiedShortcut item, string why, AsyncRelayCommand teach)
    { Item = item; FileName = item.Shortcut.FileName; Why = why; Hint = item.Result.PlatformName ?? item.Result.PublisherName ?? ""; Broken = item.Shortcut.TargetMissing; TeachCommand = teach; }
    public ClassifiedShortcut Item { get; }
    public string FileName { get; }
    public string Why { get; }
    public string Hint { get; }
    public bool Broken { get; }
    public AsyncRelayCommand TeachCommand { get; }
}

public sealed class HistoryRowViewModel
{
    public HistoryRowViewModel(HistoryItem item, AsyncRelayCommand undo) { Item = item; UndoCommand = undo; }
    public HistoryItem Item { get; }
    public string Title => AppServices.F(Item.Kind == "move" ? "HistoryMove" : "HistoryOther", Item.ShortId, Item.Moved, Item.CreatedFolders);
    public string When => Item.LocalTime.ToString("g", System.Globalization.CultureInfo.GetCultureInfo(Loc.Instance.Language == "tr" ? "tr-TR" : "en-GB"));
    public bool CanUndo => Item.CanUndo;
    public AsyncRelayCommand UndoCommand { get; }
}

public sealed class OrganizeViewModel : PageViewModel
{
    private OrganizationPlan? _plan;
    private bool _includeMedium, _acceptSubfolders = true;
    private int _selectedCount, _missingFolders;
    private bool _hasLauncherChoice;

    public OrganizeViewModel(AppServices s) : base(s)
    {
        ApplyCommand = Cmd(ApplyAsync, () => _selectedCount > 0);
        BindLaunchersCommand = Cmd(BindLaunchersAsync);
        PrepareTemplateCommand = Cmd(PrepareTemplateAsync, () => !HasFolders);
        MaterializeCommand = Cmd(MaterializeAsync, () => _missingFolders > 0);
        RescanCommand = Cmd(() => S.RefreshAsync());
        SelectAllCommand = new RelayCommand(p => { var on = string.Equals(p?.ToString(), "True", StringComparison.OrdinalIgnoreCase); foreach (var g in Groups) g.IsSelected = on; });
    }

    public override string TitleKey => "PageOrganize";

    public ObservableCollection<PlanGroupViewModel> Groups { get; } = new();
    public ObservableCollection<SkippedGroupViewModel> Skipped { get; } = new();
    public ObservableCollection<AttentionItemViewModel> Attention { get; } = new();
    public ObservableCollection<HistoryRowViewModel> History { get; } = new();

    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand BindLaunchersCommand { get; }
    public AsyncRelayCommand PrepareTemplateCommand { get; }
    public AsyncRelayCommand MaterializeCommand { get; }
    public AsyncRelayCommand RescanCommand { get; }
    public RelayCommand SelectAllCommand { get; }

    public bool IncludeMedium { get => _includeMedium; set { if (Set(ref _includeMedium, value)) RebuildPlan(); } }
    public bool AcceptSubfolders { get => _acceptSubfolders; set { if (Set(ref _acceptSubfolders, value)) RebuildPlan(); } }
    public int SelectedCount { get => _selectedCount; private set { if (Set(ref _selectedCount, value)) { Raise(nameof(Summary)); ApplyCommand.RaiseCanExecuteChanged(); } } }
    public int MissingFolders { get => _missingFolders; private set { if (Set(ref _missingFolders, value)) { Raise(nameof(HasMissingFolders)); MaterializeCommand.RaiseCanExecuteChanged(); } } }
    public bool HasMissingFolders => _missingFolders > 0;
    public bool HasLauncherChoice { get => _hasLauncherChoice; private set => Set(ref _hasLauncherChoice, value); }
    public bool HasPlan => Groups.Count > 0;
    public bool HasAttention => Attention.Count > 0;
    public bool HasFolders => S.Backend.Store.Folders.List().Count > 0;
    public string PlanId => _plan?.PlanId ?? "";
    public string Summary => AppServices.F("PlanSummary", _selectedCount, Groups.Count);

    public override void OnSnapshotChanged() { RebuildPlan(); LoadHistory(); }
    public override Task OnShownAsync() { LoadHistory(); return Task.CompletedTask; }

    public void RebuildPlan()
    {
        Raise(nameof(HasFolders));
        PrepareTemplateCommand.RaiseCanExecuteChanged();
        Groups.Clear(); Skipped.Clear(); Attention.Clear();
        var snap = S.Snapshot;
        if (snap == null) { _plan = null; Raise(nameof(HasPlan)); Raise(nameof(HasAttention)); SelectedCount = 0; return; }

        var plan = _plan = S.Backend.BuildPlan(snap, new PlanOptions(_includeMedium ? ConfidenceLevel.Medium : ConfidenceLevel.High, _acceptSubfolders, snap.Language));
        foreach (var g in plan.Groups)
            Groups.Add(new PlanGroupViewModel(g, plan.Moves.Where(m => m.Label == g.Label && m.DestPath.SequenceEqual(g.DestPath)).ToList(), RecountSelection));
        foreach (var grp in plan.Skipped.GroupBy(x => x.Reason).OrderBy(g => g.Key)) Skipped.Add(new SkippedGroupViewModel(grp.Key, grp.ToList()));

        HasLauncherChoice = plan.Skipped.Any(x => x.Reason == SkipReason.NeedsChoice && x.Detail.Contains("launcher"));
        foreach (var sk in plan.Skipped.Where(x => x.Reason == SkipReason.Unknown || (x.Reason == SkipReason.NeedsChoice && !x.Detail.Contains("launcher"))))
        {
            var item = snap.Results.FirstOrDefault(r => r.Shortcut.FileName == sk.FileName && !r.Shortcut.IsShared);
            if (item == null) continue;
            var cmd = Cmd(() => TeachAsync(item));
            Attention.Add(new AttentionItemViewModel(item, sk.Reason == SkipReason.Unknown ? AppServices.T("WhyUnknown") : ReasonLocalizer.Localize(sk.Detail), cmd));
        }
        MissingFolders = S.Backend.MissingOnDisk().Count;
        RecountSelection();
        Raise(nameof(HasPlan)); Raise(nameof(HasAttention)); Raise(nameof(PlanId)); Raise(nameof(HasFolders));
    }

    private void RecountSelection() => SelectedCount = Groups.Where(g => g.IsSelected).Sum(g => g.Count);

    private void LoadHistory()
    {
        History.Clear();
        foreach (var h in S.Backend.History().Take(20))
        {
            var item = h;
            History.Add(new HistoryRowViewModel(item, Cmd(() => UndoAsync(item))));
        }
    }

    private async Task ApplyAsync()
    {
        var snap = S.Snapshot; var plan = _plan;
        if (snap == null || plan == null) return;
        var keys = Groups.Where(g => g.IsSelected).Select(g => g.Key).ToHashSet();
        var subset = PlanBuilder.Subset(plan, snap.Desktop, m => keys.Contains(m.Label + "|" + string.Join("/", m.DestPath)));
        if (subset.Moves.Count == 0) return;

        var lines = new List<string> { AppServices.F("ConfirmApplyCount", subset.Moves.Count) };
        lines.AddRange(subset.Groups.Select(g => $"  {g.Count} {g.Label}  →  {string.Join("/", g.DestPath)}"));
        if (subset.FoldersToCreate.Count > 0) lines.Add(AppServices.F("ConfirmApplyFolders", string.Join(", ", subset.FoldersToCreate.Select(f => string.Join("/", f)).Take(8))));
        lines.Add(AppServices.T("ConfirmApplyBackup")); lines.Add(AppServices.T("ConfirmApplyUndo"));
        if (!await S.ConfirmAsync("ConfirmApplyTitle", lines, "ConfirmApplyButton")) return;

        var report = await S.RunBusyAsync("BusyApplying", () => S.Backend.Apply(subset));
        var o = report.Result.Outcome;
        S.NotifyKey("ToastMoved", ToastKind.Success, o.Moved);
        if (o.Failed > 0 || o.Skipped > 0) S.NotifyKey("ToastMoveProblems", ToastKind.Warning, o.Failed, o.Skipped);
        await S.RefreshAsync();
    }

    private async Task UndoAsync(HistoryItem h)
    {
        if (!await S.ConfirmAsync("UndoTitle", [AppServices.F("UndoConfirm", h.ShortId, h.Moved)], "UndoButton")) return;
        var r = await S.RunBusyAsync("BusyUndoing", () => S.Backend.Undo(h.Id));
        S.NotifyKey(r.Failed == 0 ? "ToastUndone" : "ToastUndoProblems", r.Failed == 0 ? ToastKind.Success : ToastKind.Warning, r.Failed);
        await S.RefreshAsync();
    }

    private async Task TeachAsync(ClassifiedShortcut item)
    {
        var dlg = new TeachDialogViewModel(S, item);
        if (!await S.Dialogs.ShowAsync(dlg)) return;
        var input = dlg.ToInput();
        if (!string.IsNullOrWhiteSpace(dlg.NewFolderPath)) input = input with { FolderId = S.Backend.EnsureFolder(dlg.NewFolderPath) };
        S.Backend.Teach(item.Facts, input);
        S.NotifyKey("ToastTaught", ToastKind.Success, item.Shortcut.FileName);
        await S.RefreshAsync();
    }

    private async Task PrepareTemplateAsync()
    {
        if (HasFolders) return;
        if (!await S.ConfirmAsync("PrepareTemplateTitle", [AppServices.T("PrepareTemplateDescription")])) return;
        if (HasFolders) return;
        var template = FolderTemplates.Default(S.Snapshot?.Language == "tr");
        await S.RunBusyAsync("BusyFolders", () => S.Backend.ApplyTemplate(template));
        await S.RefreshAsync();
    }

    private async Task BindLaunchersAsync()
    {
        var initial = S.Snapshot?.Language == "tr" ? "Oyunlar/Başlatıcılar" : "Games/Launchers";
        var dlg = new PromptDialogViewModel(AppServices.T("LaunchersTitle"), AppServices.T("LaunchersLabel"), initial, AppServices.T("Confirm"), AppServices.T("Cancel"));
        if (!await S.Dialogs.ShowAsync(dlg)) return;
        S.Backend.BindLaunchers(dlg.Text);
        S.NotifyKey("ToastLaunchersBound", ToastKind.Success);
        RebuildPlan();
    }

    private async Task MaterializeAsync()
    {
        var missing = S.Backend.MissingOnDisk();
        var lines = new List<string> { AppServices.F("ConfirmFoldersCount", missing.Count) };
        lines.AddRange(missing.Take(8).Select(m => "  " + Path.GetRelativePath(S.Backend.DesktopRoot, m)));
        if (!await S.ConfirmAsync("ConfirmFoldersTitle", lines, "Confirm")) return;
        var r = await S.RunBusyAsync("BusyFolders", () => S.Backend.Materialize());
        S.NotifyKey("ToastFoldersCreated", ToastKind.Success, r.Created.Count);
        if (r.Conflicts.Count > 0) S.NotifyKey("ToastFoldersConflict", ToastKind.Warning, r.Conflicts.Count);
        await S.RefreshAsync();
    }
}
