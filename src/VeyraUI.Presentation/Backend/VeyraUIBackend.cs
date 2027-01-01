using System.Globalization;
using VeyraUI.Core;
using VeyraUI.Core.Editing;
using VeyraUI.Core.Sharing;
using VeyraUI.Core.Transfer;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Model;
using VeyraUI.Core.Planning;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.RemoteRules;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;

namespace VeyraUI.Presentation.Backend;

/// <summary>Everything the backend needs from the operating system. Windows implementations live in VeyraUI.Windows; tests/demo use fakes.</summary>
public sealed class BackendProviders
{
    public required IShortcutReader Reader { get; init; }
    public required IInstalledAppsSource Installed { get; init; }
    public required ILauncherSource Launchers { get; init; }
    public required IDesktopLocations Desktop { get; init; }
    public IExeInfoProvider? Exe { get; init; }
    public IShellNotifier Notifier { get; init; } = new NullShellNotifier();
    public IIconExtractor? Icons { get; init; }
    public Func<string, bool>? PathExists { get; init; }
    public Func<string> SystemLanguage { get; init; } = () => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
}

public sealed record DesktopSnapshot(
    DateTimeOffset At, string Desktop, string Language, ScanResult Scan, IReadOnlyList<ClassifiedShortcut> Results,
    IReadOnlyList<LauncherReport> Launchers, IReadOnlyList<InstalledApp> Installed, RulePack Pack);

public sealed record FolderInfo(FolderNode Node, IReadOnlyList<string> Path, int ShortcutCount, bool ExistsOnDisk, bool HasLogo, IReadOnlyList<FolderInfo> Children);

public sealed record HistoryItem(Guid Id, string ShortId, DateTime LocalTime, string Kind, string Description, int Moved, int CreatedFolders, bool CanUndo);

public sealed record ApplyReport(PlanResult Result, string? BackupId, int IconsApplied);

public sealed record UndoReport(int Failed, IReadOnlyList<string> Messages);

/// <summary>
/// The one object the user interface talks to. It owns the database and wires the whole engine
/// (scan → classify → plan → apply → undo, folders, icons, backups, teaching). Every method is synchronous; the UI runs them off the UI thread.
/// </summary>
public sealed class VeyraUIBackend : IDisposable
{
    private readonly BackendProviders _p;
    private RulePack? _pack;

    public VeyraUIPaths Paths { get; }
    public SqliteStore Store { get; }
    public FolderService Folders { get; }
    public SafeMover Journal { get; }
    public BackupService ShortcutBackups { get; }

    private VeyraUIBackend(VeyraUIPaths paths, BackendProviders providers)
    {
        Paths = paths.EnsureCreated(); _p = providers;
        Store = SqliteStore.Open(paths.Database, new SqliteStoreOptions { BackupDirectory = paths.DatabaseBackups });
        Folders = new FolderService(Store);
        Journal = new SafeMover(paths.Journal);
        ShortcutBackups = new BackupService(paths.ShortcutBackups);
    }

    public static VeyraUIBackend Open(VeyraUIPaths paths, BackendProviders providers) => new(paths, providers);
    public void Dispose() => Store.Dispose();

    public string DesktopRoot => _p.Desktop.UserDesktop;
    public string? SharedDesktopRoot => _p.Desktop.SharedDesktop;
    public RulePack Pack => _pack ??= RemotePacks.Effective;

    /// <summary>Where signed rule updates come from. Set from the build; replaced only by tests.</summary>
    public RulesChannel RulesChannel { get; set; } = RulesChannel.BuiltIn();
    public RemotePackStore RemotePacks => new(Path.Combine(Paths.Root, "rules"), RulesChannel.PublicKeyPem, RulePackLoader.LoadBuiltin());
    public void ReloadPack() => _pack = null;
    /// <summary>Where bug reports go (Packs/report.url); null means they can only be saved to a file.</summary>
    public string? ReportUrl { get; set; } = RulesChannel.ReportAddress;

    // ---------------- settings ----------------
    public AppSettings LoadSettings() => new SettingsService(Store).Load();
    public void SaveSettings(AppSettings s) => new SettingsService(Store).Save(s);

    public string ResolveLanguage(AppSettings? s = null)
    {
        var l = (s ?? LoadSettings()).Language;
        return l is "tr" or "en" ? l : _p.SystemLanguage() == "tr" ? "tr" : "en";
    }

    // ---------------- scan / classify / plan ----------------
    public DesktopSnapshot Refresh()
    {
        var settings = LoadSettings(); var lang = ResolveLanguage(settings);
        var engine = new RecognitionEngine(Pack, Teaching.LoadRules(Store), lang);
        var installed = _p.Installed.GetInstalledApps();
        var launchers = _p.Launchers.Discover(installed);
        var ctx = new ClassificationContext { Games = launchers.SelectMany(l => l.Games).ToList(), Apps = new InstalledAppIndex(installed), Exe = _p.Exe };
        var managed = Store.Folders.Children(null).Select(f => f.Name).ToList();
        var scan = new ShortcutScanner(_p.Reader, _p.PathExists).Scan(DesktopLocationsBuilder.ForScan(_p.Desktop, managed));
        new ShortcutSync(Store).Apply(scan);
        var results = new ClassificationService(engine, ctx).ClassifyAll(scan.Items);
        return new DesktopSnapshot(DateTimeOffset.Now, DesktopRoot, lang, scan, results, launchers, installed, Pack);
    }

    public OrganizationPlan BuildPlan(DesktopSnapshot snap, PlanOptions options)
    {
        var settings = LoadSettings();
        var planner = new PlacementPlanner(Store, snap.Language == "tr", settings.SuggestDemoFolder);
        return PlanBuilder.Build(Store, snap.Desktop, snap.Results, planner, options with { Language = snap.Language });
    }

    public ApplyReport Apply(OrganizationPlan plan)
    {
        var full = DesktopBackup.CreateFull(Store, ShortcutBackups);                              // 1) safety copy of every shortcut
        var mover = new ShortcutMover(Store, Journal, ShortcutBackups, DesktopRoot);
        var result = new PlanExecutor(Store, mover).Execute(plan, $"plan {plan.PlanId}");         // 2) journaled moves
        var icons = Icons().Repair(LoadSettings().FolderIconStyle);                                // 3) folder icons for the folders that now exist
        return new ApplyReport(result, full.Id, icons.Applied);
    }

    public MoveOutcome MoveManually(IReadOnlyList<long> shortcutIds, long folderId)
        => new ShortcutMover(Store, Journal, ShortcutBackups, DesktopRoot)
            .Move(shortcutIds.Select(id => new MoveRequest(id, folderId)).ToList(), "manual move");

    // ---------------- history / undo ----------------
    public IReadOnlyList<HistoryItem> History() => Journal.ListBatches().Where(b => b.Completed).OrderByDescending(b => b.CreatedUtc)
        .Select(b => new HistoryItem(b.Id, b.Id.ToString("N")[..8], b.CreatedUtc.LocalDateTime, b.Kind, b.Description, b.Count(EntryState.Done), b.CreatedDirectories.Count,
            CanUndo: b.Count(EntryState.Done) > 0 || b.CreatedDirectories.Count > 0)).ToList();

    public UndoReport Undo(Guid batchId)
    {
        var b = Journal.Load(batchId);
        if (b.Kind == "move")
        {
            var o = new ShortcutMover(Store, Journal, ShortcutBackups, DesktopRoot).Undo(batchId);
            return new UndoReport(o.Failed, o.Messages);
        }
        var u = Journal.Undo(batchId);
        return new UndoReport(u.Count(EntryState.Failed), u.Entries.Where(e => e.State == EntryState.Failed).Select(e => e.Error ?? "").ToList());
    }

    // ---------------- folder tree ----------------
    public IReadOnlyList<FolderInfo> GetFolderTree()
    {
        var all = Store.Folders.List();
        var counts = Store.Shortcuts.List().Where(s => s.FolderId != null && s.Status == ShortcutStatus.Present).GroupBy(s => s.FolderId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var kids = all.ToLookup(f => f.ParentId);
        IReadOnlyList<FolderInfo> Build(long? parent, IReadOnlyList<string> prefix) => kids[parent].OrderBy(f => f.SortOrder).ThenBy(f => f.Id).Select(f =>
        {
            var path = prefix.Append(f.Name).ToList();
            return new FolderInfo(f, path, counts.GetValueOrDefault(f.Id), Directory.Exists(Path.Combine([DesktopRoot, .. path])), f.IconAssetId != null, Build(f.Id, path));
        }).ToList();
        return Build(null, []);
    }

    public IReadOnlyList<ShortcutRecord> ShortcutsIn(long folderId) => Store.Shortcuts.ByFolder(folderId).Where(s => s.Status == ShortcutStatus.Present).OrderBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Shortcuts that still sit loose on the desktop (not inside a managed folder).</summary>
    public IReadOnlyList<ShortcutRecord> LooseShortcuts() => Store.Shortcuts.List()
        .Where(s => s.Status == ShortcutStatus.Present && s.Location != ShortcutLocations.Managed).OrderBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).ToList();

    public (TemplateResult Result, int Bindings) ApplyTemplate(FolderTemplate template)
    {
        var r = Folders.ApplyTemplate(template);
        return (r, PlacementPlanner.AutoBind(Store, Pack, DateTimeOffset.UtcNow));
    }

    /// <summary>Remembers where launcher shortcuts should go ("Games/Launchers"). Moves nothing.</summary>
    public void BindLaunchers(string folderPath)
        => BindingService.Set(Store, "launchers", null, folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), DateTimeOffset.UtcNow);

    /// <summary>Returns the folder at the path, adding the missing levels to the folder list.</summary>
    public long EnsureFolder(string folderPath)
    {
        var parts = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) throw new VeyraUIException(VeyraUIError.InvalidName, "Empty folder path.");
        long? parent = null;
        for (var i = 0; i < parts.Length; i++)
            parent = (Folders.FindByPath(parts.Take(i + 1)) ?? Folders.Create(parent, parts[i])).Id;
        return parent!.Value;
    }

    public int AutoBind() => PlacementPlanner.AutoBind(Store, Pack, DateTimeOffset.UtcNow);

    public SafeMover.DirectoryBatchResult Materialize() => FolderMaterializer.Materialize(Store, Journal, DesktopRoot);

    public IReadOnlyList<string> MissingOnDisk() => FolderMaterializer.AllPaths(Store, DesktopRoot).Where(d => !Directory.Exists(d)).ToList();

    public FolderNode RenameFolder(long id, string name) => new FolderRelocator(Store, DesktopRoot).Rename(id, name);
    public FolderNode MoveFolder(long id, long? newParentId) => new FolderRelocator(Store, DesktopRoot).Move(id, newParentId);
    public FolderDeleteResult DeleteFolder(long id) => new FolderRelocator(Store, DesktopRoot).Delete(id);

    // ---------------- logos / icons ----------------
    private FolderIconManager Icons() => new(Store, new AssetStore(Paths.Assets, Store), new FolderIconService(_p.Notifier), DesktopRoot);

    public bool SetFolderLogo(long folderId, byte[] imageBytes, string fileName) => Icons().SetFromImage(folderId, imageBytes, fileName, LoadSettings().FolderIconStyle);
    public void ClearFolderLogo(long folderId) => Icons().Clear(folderId);
    public IconRepairSummary RepairIcons() => Icons().Repair(LoadSettings().FolderIconStyle);

    /// <summary>Uses the real icon of a program as the folder's logo. Returns false if no icon could be taken from it.</summary>
    public bool SetFolderLogoFromProgram(long folderId, string path, int index = 0)
    {
        var img = _p.Icons?.Extract(path, index, 256);
        return img != null && SetFolderLogo(folderId, ImageOps.ToPng(img), Path.GetFileNameWithoutExtension(path) + ".png");
    }

    // ---------------- teaching ----------------
    public UserRule Teach(ShortcutFacts facts, TeachInput input) => Teaching.Teach(Store, facts, input, DateTimeOffset.UtcNow);
    public IReadOnlyList<ResolvedUserRule> TaughtRules() => Teaching.LoadRules(Store);

    // ---------------- editor / rule sharing ----------------
    public EntityEditor Entities => new(Store, Pack, new AssetStore(Paths.Assets, Store));
    public ExportResult ExportRules() => RuleSharing.Export(Store);
    public ImportPreview PreviewRules(string json) => RuleSharing.Preview(Store, json);
    public int ImportRules(ImportPreview preview) => RuleSharing.Import(Store, preview, DateTimeOffset.UtcNow);

    // ---------------- settings archive ----------------
    private SettingsArchive Archive() => new(Store, new AssetStore(Paths.Assets, Store));
    public byte[] ExportSettings() => Archive().Export();
    public ArchiveImportResult ImportSettings(ArchiveContent content) => Archive().Import(content);
    public void BackupDatabaseDaily() => Store.BackupDaily(Paths.DatabaseBackups, DateTimeOffset.UtcNow);

    // ---------------- backups ----------------
    public BackupManifest CreateBackup() => DesktopBackup.CreateFull(Store, ShortcutBackups, "manual backup");
    public IReadOnlyList<BackupManifest> Backups() => ShortcutBackups.List();
    public RestoreResult RestoreBackup(string id) => ShortcutBackups.Restore(id);
}
