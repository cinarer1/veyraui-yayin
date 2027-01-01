using VeyraUI.Core.Transfer;
using VeyraUI.Core;
using System.Collections.ObjectModel;
using System.Reflection;
using VeyraUI.Core.Safety;
using VeyraUI.Core.Settings;

namespace VeyraUI.Presentation.ViewModels;

public sealed class BackupRow(BackupManifest m, AsyncRelayCommand restore)
{
    public string Id { get; } = m.Id;
    public string When { get; } = m.CreatedUtc.LocalDateTime.ToString("g");
    public int Files { get; } = m.Entries.Count;
    public string Label { get; } = m.Label;
    public AsyncRelayCommand RestoreCommand { get; } = restore;
}

public sealed class SettingsViewModel : PageViewModel
{
    private bool _loading;

    public SettingsViewModel(AppServices s) : base(s)
    {
        CreateBackupCommand = Cmd(async () => { var m = await S.RunBusyAsync("BusyBackup", () => S.Backend.CreateBackup()); S.NotifyKey("ToastBackupCreated", ToastKind.Success, m.Entries.Count); LoadBackups(); });
        RepairIconsCommand = Cmd(async () => { var r = await S.RunBusyAsync("BusyIcons", () => S.Backend.RepairIcons()); S.NotifyKey("ToastIconsRepaired", r.Failures.Count == 0 ? ToastKind.Success : ToastKind.Warning, r.Applied, r.Failures.Count); });
        OpenDataFolderCommand = new RelayCommand(() => S.Shell.OpenFolder(S.Backend.Paths.Root));
        Reload();
    }

    public override string TitleKey => "PageSettings";
    public AsyncRelayCommand CreateBackupCommand { get; }
    public AsyncRelayCommand RepairIconsCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public ObservableCollection<BackupRow> Backups { get; } = new();

    public string DataFolder => S.Backend.Paths.Root;
    public string VersionText => AppServices.F("VersionText", typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1");

    public override Task OnShownAsync() { Reload(); return Task.CompletedTask; }

    private void Reload()
    {
        _loading = true;
        foreach (var p in new[] { nameof(ThemeIndex), nameof(LanguageIndex), nameof(IconStyleIndex), nameof(StartWithWindows), nameof(BackgroundWatch), nameof(NotificationsEnabled), nameof(ScanIntervalMinutes), nameof(SuggestDemoFolder) }) Raise(p);
        _loading = false;
        LoadBackups();
    }

    private void Update(Func<AppSettings, AppSettings> change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (_loading) return;
        var old = S.Settings; var next = change(old);
        if (next == old) return;
        S.ApplySettings(next);
        Raise(name);
        if (old.Language != next.Language) _ = RefreshAfterLanguageChangeAsync();   // names and reasons come out in the new language
    }

    private async Task RefreshAfterLanguageChangeAsync()
    {
        try { await S.RefreshAsync(); }
        catch (Exception e) { S.ReportError(e); }
    }

    public int ThemeIndex { get => (int)S.Settings.Theme; set => Update(s => s with { Theme = (ThemeMode)Math.Clamp(value, 0, 3) }); }
    public int LanguageIndex { get => S.Settings.Language switch { "tr" => 1, "en" => 2, _ => 0 }; set => Update(s => s with { Language = value switch { 1 => "tr", 2 => "en", _ => "auto" } }); }
    public int IconStyleIndex { get => (int)S.Settings.FolderIconStyle; set => Update(s => s with { FolderIconStyle = (FolderIconStyle)Math.Clamp(value, 0, 1) }); }
    private AsyncRelayCommand? _report;
    public AsyncRelayCommand ReportCommand => _report ??= Cmd(ReportAsync);
    public Presentation.Rules.IReportSender ReportSender { get; set; } = new Presentation.Rules.HttpReportSender();

    private async Task ReportAsync()
    {
        var form = new ReportDialogViewModel();
        if (!await S.Dialogs.ShowAsync(form)) return;

        var settings = S.Settings;
        var diagnostics = new Core.Reporting.ReportDiagnostics(S.Loc.Language,
            new Dictionary<string, string>
            {
                ["theme"] = settings.Theme.ToString(), ["backgroundWatch"] = settings.BackgroundWatch.ToString(),
                ["startWithWindows"] = settings.StartWithWindows.ToString(), ["iconStyle"] = settings.FolderIconStyle.ToString(),
            },
            new Dictionary<string, int>
            {
                ["shortcuts"] = S.Snapshot?.Results.Count ?? 0, ["folders"] = S.Backend.Store.Folders.List().Count,
                ["ownRules"] = S.Backend.Store.UserRules.List().Count, ["ruleListVersion"] = (int)Math.Min(S.Backend.RemotePacks.InstalledVersion, int.MaxValue),
            },
            S.Errors.Entries);
        var version = typeof(Core.Reporting.BugReport).Assembly.GetName().Version?.ToString(3) ?? "?";
        var json = Core.Reporting.BugReport.Build(new(form.Description, form.Email, form.IncludeDiagnostics), diagnostics,
#if STORE_MSIX
            version, Environment.OSVersion.VersionString, Core.Privacy.Redactor.ForCurrentUser(), Guid.NewGuid(), DateTimeOffset.UtcNow);
#else
            Updater?.VersionNumber ?? version, Environment.OSVersion.VersionString, Core.Privacy.Redactor.ForCurrentUser(), Guid.NewGuid(), DateTimeOffset.UtcNow);
#endif

        var url = S.Backend.ReportUrl;
        var lines = new List<string> { AppServices.T(url == null ? "ReportSaveNote" : "ReportSendNote"), json };
        if (!await S.ConfirmAsync("ReportPreviewTitle", lines, url == null ? "ReportSave" : "ReportSend")) return;

        if (url != null)
        {
            var sent = false;
            try { sent = await S.RunBusyAsync("BusyReport", () => ReportSender.SendAsync(url, json).GetAwaiter().GetResult()); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { S.Errors.Add(e); }
            if (sent) { S.NotifyKey("ToastReportSent", ToastKind.Success); return; }
            S.NotifyKey("ToastReportFailed", ToastKind.Warning);
        }
        var file = S.Files.PickSaveFile(AppServices.T("ReportSave"), AppServices.T("ReportFileFilter"), "veyraui-hata-raporu.json");
        if (file == null) return;
        await File.WriteAllTextAsync(file, json);
        S.NotifyKey("ToastReportSaved", ToastKind.Success);
    }

    private Rules.RulesViewModel? _rules;
    public Rules.RulesViewModel Rules { get => _rules ??= new Presentation.Rules.RulesViewModel(S, new Presentation.Rules.HttpRulePackDownloader()); set => Set(ref _rules, value); }

#if STORE_MSIX
    public bool ShowDirectUpdates => false;
    public bool ShowStoreUpdateNotice => true;
    public object? Updater => null;
#else
    public bool ShowDirectUpdates => true;
    public bool ShowStoreUpdateNotice => false;
    private Updates.UpdateViewModel? _updater;
    /// <summary>Set by the app once the update service exists.</summary>
    public Updates.UpdateViewModel? Updater { get => _updater; set => Set(ref _updater, value); }
#endif
    public bool CheckForUpdates { get => S.Settings.CheckForUpdates; set { if (value != S.Settings.CheckForUpdates) { S.ApplySettings(S.Settings with { CheckForUpdates = value }); Raise(); } } }

    private AsyncRelayCommand? _export, _import;
    public AsyncRelayCommand ExportSettingsCommand => _export ??= Cmd(ExportSettingsAsync);
    public AsyncRelayCommand ImportSettingsCommand => _import ??= Cmd(ImportSettingsAsync);

    private async Task ExportSettingsAsync()
    {
        var file = S.Files.PickSaveFile(AppServices.T("ExportSettingsButton"), AppServices.T("ArchiveFileFilter"), "veyraui-ayarlar.zip");
        if (file == null) return;
        await File.WriteAllBytesAsync(file, S.Backend.ExportSettings());
        S.NotifyKey("ToastSettingsExported", ToastKind.Success);
    }

    private static string RuleValues(string? conditions)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(conditions ?? "[]");
            return string.Join(" + ", doc.RootElement.EnumerateArray().Select(c => c.GetProperty("value").GetString()));
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException) { return "?"; }
    }

    private async Task ImportSettingsAsync()
    {
        var file = S.Files.PickFile(AppServices.T("ImportSettingsButton"), AppServices.T("ArchiveFileFilter"));
        if (file == null) return;
        if (new FileInfo(file).Length > SettingsArchive.MaxZipBytes) throw new VeyraUIException(VeyraUIError.InvalidArchive, "File too large.");
        var content = SettingsArchive.Read(await File.ReadAllBytesAsync(file));
        var d = content.Data;
        var lines = new List<string> { AppServices.F("ImportSettingsCounts", d.Folders.Count, d.Entities.Count, d.Rules.Count, d.Bindings.Count), AppServices.T("ImportSettingsNote") };
        lines.AddRange(d.Rules.Select(r => $"  {r.Name}  ←  {RuleValues(r.Conditions)}"));   // everything that will be added is visible
        if (!await S.ConfirmAsync("ImportSettingsButton", lines, "ImportSettingsConfirm")) return;
        var result = S.Backend.ImportSettings(content);
        S.ApplySettings(S.Backend.LoadSettings());
        Reload();
        S.NotifyKey("ToastSettingsImported", ToastKind.Success, result.Folders, result.Rules, result.Skipped);
        await S.RefreshAsync();
    }

    public bool StartWithWindows { get => S.Settings.StartWithWindows; set => Update(s => s with { StartWithWindows = value }); }
    public bool BackgroundWatch { get => S.Settings.BackgroundWatch; set => Update(s => s with { BackgroundWatch = value }); }
    public bool NotificationsEnabled { get => S.Settings.NotificationsEnabled; set => Update(s => s with { NotificationsEnabled = value }); }
    public int ScanIntervalMinutes { get => S.Settings.ScanIntervalMinutes; set => Update(s => s with { ScanIntervalMinutes = Math.Clamp(value, 5, 1440) }); }
    public bool SuggestDemoFolder { get => S.Settings.SuggestDemoFolder; set => Update(s => s with { SuggestDemoFolder = value }); }

    private void LoadBackups()
    {
        Backups.Clear();
        foreach (var m in S.Backend.Backups().Take(15))
        {
            var id = m.Id;
            Backups.Add(new BackupRow(m, Cmd(async () =>
            {
                if (!await S.ConfirmAsync("RestoreTitle", [AppServices.F("RestoreConfirm", m.Entries.Count), AppServices.T("RestoreNoOverwrite")], "RestoreButton")) return;
                var r = await S.RunBusyAsync("BusyRestore", () => S.Backend.RestoreBackup(id));
                S.NotifyKey("ToastRestored", r.Failed == 0 ? ToastKind.Success : ToastKind.Warning, r.Restored, r.SkippedExisting, r.Failed);
                await S.RefreshAsync();
            })));
        }
    }
}
