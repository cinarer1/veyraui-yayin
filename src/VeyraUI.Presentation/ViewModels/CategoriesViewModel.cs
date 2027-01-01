using System.Collections.ObjectModel;
using VeyraUI.Core;
using VeyraUI.Core.Model;
using VeyraUI.Presentation.Backend;

namespace VeyraUI.Presentation.ViewModels;

public sealed class FolderNodeViewModel : ObservableObject
{
    private bool _expanded, _selected;
    private readonly Action<FolderNodeViewModel> _selectedChanged;

    public FolderNodeViewModel(FolderInfo info, Action<FolderNodeViewModel> selectedChanged, Func<long, bool> wasExpanded)
    {
        Id = info.Node.Id; Name = info.Node.Name; PathText = string.Join("/", info.Path); ShortcutCount = info.ShortcutCount;
        ExistsOnDisk = info.ExistsOnDisk; HasLogo = info.HasLogo; _selectedChanged = selectedChanged; _expanded = wasExpanded(Id);
        Children = new ObservableCollection<FolderNodeViewModel>(info.Children.Select(c => new FolderNodeViewModel(c, selectedChanged, wasExpanded)));
    }

    public long Id { get; }
    public string Name { get; }
    public string PathText { get; }
    public int ShortcutCount { get; }
    public bool ExistsOnDisk { get; }
    public bool HasLogo { get; }
    public ObservableCollection<FolderNodeViewModel> Children { get; }
    public string CountText => ShortcutCount > 0 ? ShortcutCount.ToString() : "";
    public string DiskText => AppServices.T(ExistsOnDisk ? "FolderOnDesktop" : "FolderNotYetOnDesktop");
    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    public bool IsSelected { get => _selected; set { if (Set(ref _selected, value) && value) _selectedChanged(this); } }
}

public sealed class ShortcutItemViewModel : ObservableObject
{
    private bool _selected;
    public ShortcutItemViewModel(ShortcutRecord r)
    {
        Id = r.Id; FileName = r.FileName; PathText = r.Path; IsShared = r.IsShared; IconPath = r.IconPath; IconIndex = r.IconIndex; Target = r.Target;
        LocationText = AppServices.T(r.IsShared ? "LocShared" : r.Location == ShortcutLocations.Managed ? "LocManaged" : "LocDesktop");
    }
    public long Id { get; }
    public string FileName { get; }
    public string PathText { get; }
    public bool IsShared { get; }
    public string? IconPath { get; }
    public int IconIndex { get; }
    public string? Target { get; }
    public string LocationText { get; }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
}

public sealed class CategoriesViewModel : PageViewModel
{
    private FolderNodeViewModel? _selectedFolder;
    private bool _showLoose;
    private readonly HashSet<long> _expanded = new();
    private bool _firstLoad = true;

    public CategoriesViewModel(AppServices s) : base(s)
    {
        AddRootCommand = Cmd(() => AddAsync(null));
        AddChildCommand = Cmd(() => AddAsync(_selectedFolder?.Id), () => _selectedFolder != null);
        RenameCommand = Cmd(RenameAsync, () => _selectedFolder != null);
        DeleteCommand = Cmd(DeleteAsync, () => _selectedFolder != null);
        MoveUpCommand = Cmd(() => ReorderAsync(-1), () => _selectedFolder != null);
        MoveDownCommand = Cmd(() => ReorderAsync(+1), () => _selectedFolder != null);
        SetLogoCommand = Cmd(SetLogoAsync, () => _selectedFolder != null);
        LogoFromShortcutCommand = Cmd(LogoFromShortcutAsync, () => _selectedFolder != null);
        ClearLogoCommand = Cmd(ClearLogoAsync, () => _selectedFolder?.HasLogo == true);
        MaterializeCommand = Cmd(MaterializeAsync);
        MoveSelectedHereCommand = Cmd(() => DropShortcutsAsync(LooseShortcuts.Where(x => x.IsSelected).Select(x => x.Id).ToList(), _selectedFolder!.Id), () => _selectedFolder != null);
    }

    public override string TitleKey => "PageCategories";
    public ObservableCollection<FolderNodeViewModel> Roots { get; } = new();
    public ObservableCollection<ShortcutItemViewModel> FolderShortcuts { get; } = new();
    public ObservableCollection<ShortcutItemViewModel> LooseShortcuts { get; } = new();

    public AsyncRelayCommand AddRootCommand { get; }
    public AsyncRelayCommand AddChildCommand { get; }
    public AsyncRelayCommand RenameCommand { get; }
    public AsyncRelayCommand DeleteCommand { get; }
    public AsyncRelayCommand MoveUpCommand { get; }
    public AsyncRelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand SetLogoCommand { get; }
    public AsyncRelayCommand LogoFromShortcutCommand { get; }
    public AsyncRelayCommand ClearLogoCommand { get; }
    public AsyncRelayCommand MaterializeCommand { get; }
    public AsyncRelayCommand MoveSelectedHereCommand { get; }

    public bool HasFolders => Roots.Count > 0;
    public bool ShowLoose { get => _showLoose; set => Set(ref _showLoose, value); }
    public FolderNodeViewModel? SelectedFolder
    {
        get => _selectedFolder;
        private set { if (Set(ref _selectedFolder, value)) { LoadFolderShortcuts(); RaiseCommands(); Raise(nameof(HasSelection)); Raise(nameof(SelectedTitle)); } }
    }
    public bool HasSelection => _selectedFolder != null;
    public string SelectedTitle => _selectedFolder?.PathText ?? AppServices.T("NoFolderSelected");

    public override void OnSnapshotChanged() => Reload();
    public override Task OnShownAsync() { Reload(); return Task.CompletedTask; }

    private void RaiseCommands()
    {
        foreach (var c in new[] { AddChildCommand, RenameCommand, DeleteCommand, MoveUpCommand, MoveDownCommand, SetLogoCommand, LogoFromShortcutCommand, ClearLogoCommand, MoveSelectedHereCommand }) c.RaiseCanExecuteChanged();
    }

    public void Reload(long? select = null)
    {
        var keep = select ?? _selectedFolder?.Id;
        if (!_firstLoad) CaptureExpansion(Roots);
        Roots.Clear();
        foreach (var info in S.Backend.GetFolderTree())
            Roots.Add(new FolderNodeViewModel(info, n => SelectedFolder = n, id => _firstLoad ? true : _expanded.Contains(id)));
        _firstLoad = false;
        _selectedFolder = null; Raise(nameof(SelectedFolder));
        var node = keep == null ? null : Find(Roots, keep.Value);
        if (node != null) node.IsSelected = true; else { LoadFolderShortcuts(); RaiseCommands(); Raise(nameof(HasSelection)); Raise(nameof(SelectedTitle)); }
        LoadLoose();
        Raise(nameof(HasFolders));
    }

    private void CaptureExpansion(IEnumerable<FolderNodeViewModel> nodes)
    {
        foreach (var n in nodes) { if (n.IsExpanded) _expanded.Add(n.Id); else _expanded.Remove(n.Id); CaptureExpansion(n.Children); }
    }

    private static FolderNodeViewModel? Find(IEnumerable<FolderNodeViewModel> nodes, long id)
    {
        foreach (var n in nodes) { if (n.Id == id) return n; var f = Find(n.Children, id); if (f != null) return f; }
        return null;
    }

    private void LoadFolderShortcuts()
    {
        FolderShortcuts.Clear();
        if (_selectedFolder != null) foreach (var r in S.Backend.ShortcutsIn(_selectedFolder.Id)) FolderShortcuts.Add(new ShortcutItemViewModel(r));
    }

    private void LoadLoose() { LooseShortcuts.Clear(); foreach (var r in S.Backend.LooseShortcuts()) LooseShortcuts.Add(new ShortcutItemViewModel(r)); }

    // ---------------- folder commands ----------------
    private async Task AddAsync(long? parentId)
    {
        var dlg = new PromptDialogViewModel(AppServices.T(parentId == null ? "NewFolderTitle" : "NewSubfolderTitle"), AppServices.T("FolderNameLabel"), "", AppServices.T("Confirm"), AppServices.T("Cancel"));
        if (!await S.Dialogs.ShowAsync(dlg)) return;
        var node = S.Backend.Folders.Create(parentId, dlg.Text);
        S.NotifyKey("ToastFolderAdded", ToastKind.Success, node.Name);
        Reload(node.Id);
    }

    private async Task RenameAsync()
    {
        var f = _selectedFolder!;
        var dlg = new PromptDialogViewModel(AppServices.T("RenameTitle"), AppServices.T("FolderNameLabel"), f.Name, AppServices.T("Confirm"), AppServices.T("Cancel"));
        if (!await S.Dialogs.ShowAsync(dlg)) return;
        await S.RunBusyAsync("BusyFolders", () => S.Backend.RenameFolder(f.Id, dlg.Text));
        S.NotifyKey("ToastFolderRenamed", ToastKind.Success);
        await S.RefreshAsync(); Reload(f.Id);
    }

    private async Task DeleteAsync()
    {
        var f = _selectedFolder!;
        if (!await S.ConfirmAsync("DeleteFolderTitle", [AppServices.F("DeleteFolderConfirm", f.PathText)], "Delete", danger: true)) return;
        var res = S.Backend.DeleteFolder(f.Id);
        S.NotifyKey(res.DiskFolderKept ? "ToastFolderDeletedKept" : "ToastFolderDeleted", res.DiskFolderKept ? ToastKind.Warning : ToastKind.Success);
        Reload(null);
    }

    private Task ReorderAsync(int delta)
    {
        var f = _selectedFolder!;
        var node = S.Backend.Store.Folders.Get(f.Id)!;
        var siblings = S.Backend.Store.Folders.Children(node.ParentId).Select(x => x.Id).ToList();
        var i = siblings.IndexOf(f.Id); var j = i + delta;
        if (j < 0 || j >= siblings.Count) return Task.CompletedTask;
        (siblings[i], siblings[j]) = (siblings[j], siblings[i]);
        S.Backend.Folders.Reorder(node.ParentId, siblings);
        Reload(f.Id);
        return Task.CompletedTask;
    }

    private async Task MaterializeAsync()
    {
        var missing = S.Backend.MissingOnDisk();
        if (missing.Count == 0) { S.NotifyKey("ToastNothingToCreate"); return; }
        if (!await S.ConfirmAsync("ConfirmFoldersTitle", [AppServices.F("ConfirmFoldersCount", missing.Count)], "Confirm")) return;
        var r = await S.RunBusyAsync("BusyFolders", () => S.Backend.Materialize());
        S.NotifyKey("ToastFoldersCreated", ToastKind.Success, r.Created.Count);
        Reload();
    }

    // ---------------- drag & drop targets (called from the view) ----------------
    public async Task MoveFolderAsync(long folderId, long? newParentId)
    {
        try
        {
            await S.RunBusyAsync("BusyFolders", () => S.Backend.MoveFolder(folderId, newParentId));
            await S.RefreshAsync(); Reload(folderId);
        }
        catch (Exception e) { S.ReportError(e); }
    }

    public async Task DropShortcutsAsync(IReadOnlyList<long> ids, long folderId)
    {
        try
        {
            if (ids.Count == 0) return;
            var target = Find(Roots, folderId);
            if (!await S.ConfirmAsync("ConfirmMoveTitle", [AppServices.F("ConfirmMoveCount", ids.Count, target?.PathText ?? ""), AppServices.T("ConfirmApplyBackup")], "Confirm")) return;
            var o = await S.RunBusyAsync("BusyApplying", () => S.Backend.MoveManually(ids, folderId));
            S.NotifyKey("ToastMoved", ToastKind.Success, o.Moved);
            if (o.Failed > 0 || o.Skipped > 0) S.NotifyKey("ToastMoveProblems", ToastKind.Warning, o.Failed, o.Skipped);
            await S.RefreshAsync(); Reload(folderId);
        }
        catch (Exception e) { S.ReportError(e); }
    }

    // ---------------- logos ----------------
    private async Task SetLogoAsync()
    {
        var f = _selectedFolder!;
        var file = S.Files.PickFile(AppServices.T("PickLogoTitle"), AppServices.T("PickLogoFilter"));
        if (file == null) return;
        try
        {
            var applied = await S.RunBusyAsync("BusyIcons", () => S.Backend.SetFolderLogo(f.Id, File.ReadAllBytes(file), Path.GetFileName(file)));
            S.NotifyKey(applied ? "ToastLogoApplied" : "ToastLogoStored", ToastKind.Success);
        }
        catch (NotSupportedException) { S.NotifyKey("ErrSvg", ToastKind.Error); return; }
        catch (InvalidDataException) { S.NotifyKey("ErrImage", ToastKind.Error); return; }
        Reload(f.Id);
    }

    private async Task LogoFromShortcutAsync()
    {
        var f = _selectedFolder!;
        var sc = FolderShortcuts.Concat(LooseShortcuts).FirstOrDefault(x => x.IsSelected);
        if (sc == null) { S.NotifyKey("ErrPickShortcutFirst", ToastKind.Warning); return; }
        var path = !string.IsNullOrEmpty(sc.IconPath) && File.Exists(sc.IconPath) ? sc.IconPath : sc.Target;
        var ok = path != null && await S.RunBusyAsync("BusyIcons", () => S.Backend.SetFolderLogoFromProgram(f.Id, path, sc.IconIndex));
        S.NotifyKey(ok ? "ToastLogoApplied" : "ErrNoIcon", ok ? ToastKind.Success : ToastKind.Error);
        Reload(f.Id);
    }

    private Task ClearLogoAsync()
    {
        S.Backend.ClearFolderLogo(_selectedFolder!.Id);
        S.NotifyKey("ToastLogoCleared", ToastKind.Success);
        Reload(_selectedFolder.Id);
        return Task.CompletedTask;
    }
}
