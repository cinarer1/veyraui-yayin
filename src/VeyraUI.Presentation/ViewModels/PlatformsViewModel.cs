using System.Collections.ObjectModel;
using VeyraUI.Core;
using VeyraUI.Core.Editing;
using VeyraUI.Core.Sharing;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Presentation.ViewModels;

public sealed record PlatformRow(string Name, string Status, int Games, int Shortcuts, string Detail, bool Found);
public sealed record PublisherRow(string Name, int Shortcuts, string Apps);
public sealed record AppRow(string FileName, string App, string Publisher, string Platform, string Category, string Kind, string Level, string Score);
public sealed record BindingRowData(long Id, string Kind, string Key, string Folder);

public sealed class RuleRow(long id, string name, string summary, AsyncRelayCommand remove)
{
    public long Id { get; } = id;
    public string Name { get; } = name;
    public string Summary { get; } = summary;
    public AsyncRelayCommand RemoveCommand { get; } = remove;
}

public sealed class BindingRow(BindingRowData d, AsyncRelayCommand remove)
{
    public long Id { get; } = d.Id;
    public string Kind { get; } = d.Kind;
    public string Key { get; } = d.Key;
    public string Folder { get; } = d.Folder;
    public AsyncRelayCommand RemoveCommand { get; } = remove;
}

public sealed class EntityRow
{
    public required string Name { get; init; }
    public required string Info { get; init; }
    public required bool CanLink { get; init; }
    public required bool HasLogo { get; init; }
    public required bool CanApplyLogo { get; init; }
    public required AsyncRelayCommand RenameCommand { get; init; }
    public required AsyncRelayCommand LinkCommand { get; init; }
    public required AsyncRelayCommand DeleteCommand { get; init; }
    public required AsyncRelayCommand LogoCommand { get; init; }
    public required AsyncRelayCommand ClearLogoCommand { get; init; }
    public required AsyncRelayCommand ApplyLogoCommand { get; init; }
}

/// <summary>Overview of what VeyraUI recognised (platforms, publishers, apps) plus the rules, folder links and own records the user can edit.</summary>
public sealed class PlatformsViewModel : PageViewModel
{
    private int _tab;
    private string _filter = "";

    private int _editorType;

    public PlatformsViewModel(AppServices s) : base(s)
    {
        AddEntityCommand = Cmd(AddEntityAsync);
        ExportRulesCommand = Cmd(ExportRulesAsync);
        ImportRulesCommand = Cmd(ImportRulesAsync);
        s.OnLanguageChanged(LoadEntities);
    }

    public ObservableCollection<EntityRow> Entities { get; } = new();
    public AsyncRelayCommand AddEntityCommand { get; }
    public AsyncRelayCommand ExportRulesCommand { get; }
    public AsyncRelayCommand ImportRulesCommand { get; }
    /// <summary>0 = publishers, 1 = platforms, 2 = apps.</summary>
    public int EditorTypeIndex { get => _editorType; set { if (Set(ref _editorType, Math.Clamp(value, 0, 2))) LoadEntities(); } }
    public bool IsEditorTab => _tab == 4;
    public override string TitleKey => "PagePlatforms";

    public ObservableCollection<PlatformRow> PlatformRows { get; } = new();
    public ObservableCollection<PublisherRow> PublisherRows { get; } = new();
    public ObservableCollection<AppRow> AppRows { get; } = new();
    public ObservableCollection<RuleRow> Rules { get; } = new();
    public ObservableCollection<BindingRow> Bindings { get; } = new();

    public int SelectedTab { get => _tab; set { if (Set(ref _tab, value)) { Raise(nameof(IsPlatformsTab)); Raise(nameof(IsPublishersTab)); Raise(nameof(IsAppsTab)); Raise(nameof(IsRulesTab)); Raise(nameof(IsEditorTab)); } } }
    public bool IsPlatformsTab => _tab == 0;
    public bool IsPublishersTab => _tab == 1;
    public bool IsAppsTab => _tab == 2;
    public bool IsRulesTab => _tab == 3;
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) LoadApps(); } }

    public override void OnSnapshotChanged() => Reload();
    public override Task OnShownAsync() { Reload(); return Task.CompletedTask; }

    private void Reload()
    {
        var snap = S.Snapshot;
        PlatformRows.Clear(); PublisherRows.Clear();
        if (snap != null)
        {
            var known = snap.Results.Where(r => !r.Result.IsUnknown).ToList();
            foreach (var l in snap.Launchers.OrderByDescending(l => l.Found).ThenBy(l => l.Platform))
                PlatformRows.Add(new PlatformRow(l.Platform, AppServices.T(l.Found ? "LauncherFound" : "LauncherNotFound"), l.Games.Count,
                    known.Count(r => r.Result.PlatformName == l.Platform), LocalizeDetail(l.Detail), l.Found));
            foreach (var g in known.Where(r => r.Result.PublisherName != null).GroupBy(r => r.Result.PublisherName!).OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
                PublisherRows.Add(new PublisherRow(g.Key, g.Count(), string.Join(", ", g.Select(r => r.Result.AppName ?? r.Shortcut.FileName).Distinct().Take(5))));
        }
        LoadApps(); LoadRules(); LoadEntities();
    }

    private void LoadApps()
    {
        AppRows.Clear();
        var snap = S.Snapshot; if (snap == null) return;
        var q = _filter.Trim();
        foreach (var r in snap.Results.OrderBy(r => r.Shortcut.FileName, StringComparer.CurrentCultureIgnoreCase))
        {
            var c = r.Result;
            var row = new AppRow(r.Shortcut.FileName, c.AppName ?? "", c.PublisherName ?? "", c.PlatformName ?? "", c.CategoryName ?? "", ReasonLocalizer.Kind(c.Kind), ReasonLocalizer.Level(c.Level), c.Score.ToString("P0"));
            if (q.Length == 0 || new[] { row.FileName, row.App, row.Publisher, row.Platform, row.Category }.Any(x => x.Contains(q, StringComparison.CurrentCultureIgnoreCase))) AppRows.Add(row);
        }
    }

    private void LoadRules()
    {
        Rules.Clear(); Bindings.Clear();
        foreach (var r in S.Backend.TaughtRules())
        {
            var id = r.Id;
            var summary = string.Join(" · ", new[] { r.AppName, r.PublisherName, r.PlatformName, r.CategoryName }.Where(x => !string.IsNullOrEmpty(x)));
            Rules.Add(new RuleRow(id, r.Name, summary, Cmd(async () =>
            {
                if (!await S.ConfirmAsync("RemoveRuleTitle", [AppServices.F("RemoveRuleConfirm", r.Name)], "Delete", danger: true)) return;
                S.Backend.Store.UserRules.Delete(id); S.NotifyKey("ToastRuleRemoved", ToastKind.Success);
                await S.RefreshAsync();
            })));
        }
        foreach (var b in S.Backend.Store.FolderBindings.List().OrderBy(b => b.EntityKind).ThenBy(b => b.EntityKey))
        {
            var id = b.Id;
            var folder = string.Join("/", S.Backend.Folders.GetSegments(b.FolderId));
            Bindings.Add(new BindingRow(new BindingRowData(id, BindingKindText(b.EntityKind), BindingName(b.EntityKind, b.EntityKey), folder), Cmd(() =>
            {
                S.Backend.Store.FolderBindings.Delete(id); S.NotifyKey("ToastBindingRemoved", ToastKind.Success); Reload();
                return Task.CompletedTask;
            })));
        }
    }

    private static string BindingKindText(string kind) => AppServices.T("Binding_" + kind);

    /// <summary>Folder links are stored by an upper-case key; show the name it stands for.</summary>
    private string BindingName(string kind, string key)
    {
        if (kind == BindingKinds.Special)
            return key == BindingKinds.SpecialLaunchers ? AppServices.T("BindingLaunchers") : key == BindingKinds.SpecialOtherGames ? AppServices.T("BindingOtherGames") : key;
        var pack = S.Backend.Pack;
        var names = kind switch
        {
            BindingKinds.Platform => pack.Platforms.Select(x => x.Name).Concat(S.Backend.Store.Platforms.List().Select(x => x.Name)),
            BindingKinds.Publisher => pack.Publishers.Select(x => x.Name).Concat(S.Backend.Store.Publishers.List().Select(x => x.Name)),
            BindingKinds.App => pack.Apps.Select(x => x.Name).Concat(S.Backend.Store.Apps.List().Select(x => x.Name)),
            _ => pack.Categories.SelectMany(x => x.Names.OrderByDescending(n => n.Key == S.Loc.Language).Select(n => n.Value)).Concat(S.Backend.Store.Categories.List().Select(x => x.Name)),
        };
        return names.FirstOrDefault(n => Core.Text.Names.Key(n) == key) ?? key;
    }

    // the launcher scanners report short English notes; paths and registry keys are shown as they are
    private static string LocalizeDetail(string? d) => d switch
    {
        null => "",
        "presence only" => AppServices.T("DetailPresenceOnly"),
        "not found" => AppServices.T("LauncherNotFound"),
        "registry" => AppServices.T("DetailRegistry"),
        _ when d.StartsWith("launcher installed") => AppServices.T("DetailFromShortcuts"),
        _ => d,
    };

    // ---------------- editor ----------------
    private EntityType EditorType => (EntityType)_editorType;

    private void LoadEntities()
    {
        Entities.Clear();
        var editor = S.Backend.Entities;
        foreach (var e in editor.List(EditorType))
        {
            var info = string.Join(" · ", new[]
            {
                e.PublisherName == null ? null : AppServices.F("ReasonPublisher", e.PublisherName),
                AppServices.F("EntityRuleCount", e.RuleCount),
                e.LogoAssetId == null ? null : AppServices.T("EntityHasLogo"),
            }.Where(x => x != null));
            Entities.Add(new EntityRow
            {
                Name = e.Name, Info = info, CanLink = e.Type != EntityType.Publisher, HasLogo = e.LogoAssetId != null,
                CanApplyLogo = e.LogoAssetId != null && editor.LinkedFolder(e) != null,
                RenameCommand = Cmd(() => RenameAsync(e)), LinkCommand = Cmd(() => LinkAsync(e)), DeleteCommand = Cmd(() => DeleteAsync(e)),
                LogoCommand = Cmd(() => SetLogoAsync(e)), ClearLogoCommand = Cmd(() => ClearLogoAsync(e)), ApplyLogoCommand = Cmd(() => ApplyLogoAsync(e)),
            });
        }
    }

    private async Task<string?> AskNameAsync(string titleKey, string initial)
    {
        var dlg = new PromptDialogViewModel(AppServices.T(titleKey), AppServices.T("EntityNameLabel"), initial, AppServices.T("Confirm"), AppServices.T("Cancel"));
        return await S.Dialogs.ShowAsync(dlg) ? dlg.Text : null;
    }

    private async Task AfterEditAsync()
    {
        await S.RefreshAsync();   // names feed recognition
        Reload();
    }

    private async Task AddEntityAsync()
    {
        if (await AskNameAsync("EntityAddTitle", "") is not { } name) return;
        S.Backend.Entities.Add(EditorType, name);
        await AfterEditAsync();
    }

    private async Task RenameAsync(EntityInfo e)
    {
        if (await AskNameAsync("RenameTitle", e.Name) is not { } name) return;
        S.Backend.Entities.Rename(e.Type, e.Id, name);
        await AfterEditAsync();
    }

    private async Task LinkAsync(EntityInfo e)
    {
        var options = new List<NamedOption<long?>> { new(AppServices.T("EntityNoPublisher"), null) };
        options.AddRange(S.Backend.Entities.List(EntityType.Publisher).Select(p => new NamedOption<long?>(p.Name, p.Id)));
        var dlg = new ChoiceDialogViewModel(AppServices.T("EntityLinkTitle"), e.Name, options, e.PublisherId, AppServices.T("Confirm"), AppServices.T("Cancel"));
        if (!await S.Dialogs.ShowAsync(dlg)) return;
        S.Backend.Entities.SetPublisher(e.Type, e.Id, dlg.Selected.Value);
        await AfterEditAsync();
    }

    private async Task DeleteAsync(EntityInfo e)
    {
        if (!await S.ConfirmAsync("EntityDeleteTitle", [AppServices.F("EntityDeleteConfirm", e.Name)], "Delete", danger: true)) return;
        S.Backend.Entities.Delete(e.Type, e.Id);
        await AfterEditAsync();
    }

    private Task SetLogoAsync(EntityInfo e)
    {
        var file = S.Files.PickFile(AppServices.T("PickLogoTitle"), AppServices.T("PickLogoFilter"));
        if (file == null) return Task.CompletedTask;
        try { S.Backend.Entities.SetLogo(e.Type, e.Id, File.ReadAllBytes(file), Path.GetFileName(file)); }
        catch (NotSupportedException) { S.NotifyKey("ErrSvg", ToastKind.Error); return Task.CompletedTask; }
        catch (InvalidDataException) { S.NotifyKey("ErrImage", ToastKind.Error); return Task.CompletedTask; }
        S.NotifyKey("ToastEntityLogoSaved", ToastKind.Success);
        LoadEntities();
        return Task.CompletedTask;
    }

    private Task ClearLogoAsync(EntityInfo e)
    {
        S.Backend.Entities.ClearLogo(e.Type, e.Id);
        S.NotifyKey("ToastLogoCleared", ToastKind.Success);
        LoadEntities();
        return Task.CompletedTask;
    }

    private async Task ApplyLogoAsync(EntityInfo e)
    {
        var editor = S.Backend.Entities;
        if (editor.LinkedFolder(e) is not { } folder || editor.ReadLogo(e) is not { } bytes) return;
        var path = string.Join("/", S.Backend.Folders.GetSegments(folder));
        if (!await S.ConfirmAsync("EntityApplyLogoTitle", [AppServices.F("EntityApplyLogoConfirm", path)])) return;
        var applied = await S.RunBusyAsync("BusyIcons", () => S.Backend.SetFolderLogo(folder, bytes, "logo.png"));
        S.NotifyKey(applied ? "ToastLogoApplied" : "ToastLogoStored", ToastKind.Success);
    }

    // ---------------- rule sharing ----------------
    private static string Describe(SharedRule r) => $"  {r.Label}  ←  {r.Value}";

    private async Task ExportRulesAsync()
    {
        var export = S.Backend.ExportRules();
        if (export.Rules.Count == 0) { S.NotifyKey("ToastNothingToExport", ToastKind.Warning, export.Skipped); return; }
        var lines = new List<string> { AppServices.F("ExportCount", export.Rules.Count, export.Skipped), AppServices.T("ExportCheckNames") };
        lines.AddRange(export.Rules.Select(Describe));
        if (!await S.ConfirmAsync("ExportTitle", lines, "ExportButton")) return;
        var file = S.Files.PickSaveFile(AppServices.T("ExportTitle"), AppServices.T("RuleFileFilter"), "veyraui-rules.json");
        if (file == null) return;
        await File.WriteAllTextAsync(file, export.Json);
        S.NotifyKey("ToastRulesExported", ToastKind.Success, export.Rules.Count);
    }

    private async Task ImportRulesAsync()
    {
        var file = S.Files.PickFile(AppServices.T("ImportTitle"), AppServices.T("RuleFileFilter"));
        if (file == null) return;
        if (new FileInfo(file).Length > RuleSharing.MaxBytes) throw new VeyraUIException(VeyraUIError.InvalidRuleFile, "File too large.");
        var preview = S.Backend.PreviewRules(await File.ReadAllTextAsync(file));
        var left = AppServices.F("ImportLeftOut", preview.Invalid, preview.Duplicates, preview.Covered);
        if (preview.Rules.Count == 0) { S.Notify(AppServices.T("ToastNothingToImport") + " " + left, ToastKind.Warning); return; }
        var lines = new List<string> { AppServices.F("ImportCount", preview.Rules.Count), left };
        lines.AddRange(preview.Rules.Select(Describe));
        if (!await S.ConfirmAsync("ImportTitle", lines, "ImportButton")) return;
        S.NotifyKey("ToastRulesImported", ToastKind.Success, S.Backend.ImportRules(preview));
        await AfterEditAsync();
    }
}
