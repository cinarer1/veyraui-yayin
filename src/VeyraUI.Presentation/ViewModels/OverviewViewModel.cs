using System.Collections.ObjectModel;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Presentation.Backend;

namespace VeyraUI.Presentation.ViewModels;

public sealed record StatCard(string Label, int Value, string Glyph, bool IsAccent);
public sealed record LauncherRow(string Name, string Status, int Games, bool Found);

public sealed class OverviewViewModel : PageViewModel
{
    private readonly MainViewModel _main;
    private int _total, _games, _programs, _launchers, _webApps, _unknown, _broken, _duplicates, _publishers, _platforms, _pending, _folders;
    private string _lastScan = "";

    public OverviewViewModel(AppServices s, MainViewModel main) : base(s)
    {
        _main = main;
        RescanCommand = Cmd(() => S.RefreshAsync());
        OpenOrganizeCommand = Cmd(() => _main.NavigateAsync("organize"));
        S.OnLanguageChanged(Recompute);
    }

    public override string TitleKey => "PageOverview";
    public AsyncRelayCommand RescanCommand { get; }
    public AsyncRelayCommand OpenOrganizeCommand { get; }

    public int Total { get => _total; private set => Set(ref _total, value); }
    public int Games { get => _games; private set => Set(ref _games, value); }
    public int Programs { get => _programs; private set => Set(ref _programs, value); }
    public int Launchers { get => _launchers; private set => Set(ref _launchers, value); }
    public int WebApps { get => _webApps; private set => Set(ref _webApps, value); }
    public int Unknown { get => _unknown; private set => Set(ref _unknown, value); }
    public int Broken { get => _broken; private set => Set(ref _broken, value); }
    public int DuplicateGroups { get => _duplicates; private set => Set(ref _duplicates, value); }
    public int Publishers { get => _publishers; private set => Set(ref _publishers, value); }
    public int Platforms { get => _platforms; private set => Set(ref _platforms, value); }
    public int Pending { get => _pending; private set { if (Set(ref _pending, value)) Raise(nameof(HasPending)); } }
    public int Folders { get => _folders; private set => Set(ref _folders, value); }
    public bool HasPending => _pending > 0;
    public string LastScan { get => _lastScan; private set => Set(ref _lastScan, value); }
    public bool HasData => S.Snapshot != null;

    public ObservableCollection<StatCard> Stats { get; } = new();
    public ObservableCollection<CountRow> Categories { get; } = new();
    public ObservableCollection<LauncherRow> LauncherRows { get; } = new();
    public ObservableCollection<HistoryRowViewModel> Recent { get; } = new();

    public override void OnSnapshotChanged() => Recompute();
    public override Task OnShownAsync() { Recompute(); return Task.CompletedTask; }

    private void Recompute()
    {
        Raise(nameof(HasData));
        Stats.Clear(); Categories.Clear(); LauncherRows.Clear(); Recent.Clear();
        foreach (var h in S.Backend.History().Take(5)) Recent.Add(new HistoryRowViewModel(h, new AsyncRelayCommand(() => Task.CompletedTask)));
        Folders = S.Backend.Store.Folders.List().Count;

        var snap = S.Snapshot;
        if (snap == null) { Total = Games = Programs = Launchers = WebApps = Unknown = Broken = DuplicateGroups = Publishers = Platforms = Pending = 0; LastScan = ""; return; }

        var r = snap.Results;
        Total = r.Count;
        Games = r.Count(x => x.Result.Kind == EntryKind.Game && !x.Result.IsUnknown);
        Programs = r.Count(x => x.Result.Kind == EntryKind.Program && !x.Result.IsUnknown);
        Launchers = r.Count(x => x.Result.Kind == EntryKind.Launcher && !x.Result.IsUnknown);
        WebApps = r.Count(x => x.Result.Kind == EntryKind.WebApp && !x.Result.IsUnknown);
        Unknown = r.Count(x => x.Result.IsUnknown);
        Broken = r.Count(x => x.Shortcut.TargetMissing);
        DuplicateGroups = DuplicateFinder.Find(snap.Scan.Items.Select(i => new ShortcutIdentity(i.FileName, i.Target, i.Arguments, i.WorkingDir))).Count;
        Publishers = r.Where(x => !x.Result.IsUnknown && x.Result.PublisherName != null).Select(x => x.Result.PublisherName).Distinct().Count();
        Platforms = r.Where(x => !x.Result.IsUnknown && x.Result.PlatformName != null).Select(x => x.Result.PlatformName).Distinct().Count();
        Pending = S.Backend.BuildPlan(snap, new PlanOptions(ConfidenceLevel.High, true, snap.Language)).Moves.Count;
        LastScan = AppServices.F("LastScanAt", snap.At.LocalDateTime.ToString("t"));
        Stats.Add(new StatCard(AppServices.T("StatPending"), Pending, "\uE8FB", true));
        Stats.Add(new StatCard(AppServices.T("StatTotal"), Total, "\uE8A1", false));
        Stats.Add(new StatCard(AppServices.T("StatGames"), Games, "\uE7FC", false));
        Stats.Add(new StatCard(AppServices.T("StatPrograms"), Programs, "\uE71D", false));
        Stats.Add(new StatCard(AppServices.T("StatLaunchers"), Launchers, "\uE768", false));
        Stats.Add(new StatCard(AppServices.T("StatWebApps"), WebApps, "\uE774", false));
        Stats.Add(new StatCard(AppServices.T("StatUnknown"), Unknown, "\uE897", false));
        Stats.Add(new StatCard(AppServices.T("StatBroken"), Broken, "\uE783", false));
        Stats.Add(new StatCard(AppServices.T("StatPublishers"), Publishers, "\uE716", false));
        Stats.Add(new StatCard(AppServices.T("StatPlatforms"), Platforms, "\uE7F4", false));
        Stats.Add(new StatCard(AppServices.T("StatFolders"), Folders, "\uE8B7", false));

        foreach (var g in r.Where(x => !x.Result.IsUnknown && x.Result.CategoryName != null).GroupBy(x => x.Result.CategoryName!).OrderByDescending(g => g.Count()))
            Categories.Add(new CountRow(g.Key, g.Count()));
        foreach (var l in snap.Launchers.OrderByDescending(l => l.Found).ThenBy(l => l.Platform))
            LauncherRows.Add(new LauncherRow(l.Platform, AppServices.T(l.Found ? "LauncherFound" : "LauncherNotFound"), l.Games.Count, l.Found));
    }
}
