using VeyraUI.Core.RemoteRules;
using System.Globalization;
using VeyraUI.Core;
using VeyraUI.Core.Launchers;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Shortcuts;
using VeyraUI.Storage.Sqlite;
using VeyraUI.Windows;

namespace VeyraUI.Cli;

internal sealed record PipelineResult(
    AppSettings Settings, string Lang, RulePack Pack, IReadOnlyList<LauncherReport> Launchers, IReadOnlyList<InstalledApp> Installed,
    ScanResult Scan, IReadOnlyList<ClassifiedShortcut> Results, string Desktop);

/// <summary>Scan → sync to the database → classify. Read-only on the desktop.</summary>
internal static class Pipeline
{
    public static SqliteStore OpenStore(VeyraUIPaths p) => SqliteStore.Open(p.Database, new SqliteStoreOptions { BackupDirectory = p.DatabaseBackups });

    /// <summary>Built-in rules plus the verified download, exactly as the application sees them.</summary>
    public static RulePack EffectivePack(VeyraUIPaths paths)
        => new RemotePackStore(Path.Combine(paths.Root, "rules"), RulesChannel.BuiltIn().PublicKeyPem, RulePackLoader.LoadBuiltin()).Effective;

    public static string Language(string[] args, AppSettings s)
    {
        var l = Commands.Opt(args, "--lang") ?? s.Language;
        return l is "tr" or "en" ? l : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
    }

    public static PipelineResult Run(SqliteStore store, VeyraUIPaths paths, string[] args)
    {
        var settings = new SettingsService(store).Load();
        var lang = Language(args, settings);
        var pack = EffectivePack(paths);
        var engine = new RecognitionEngine(pack, Teaching.LoadRules(store), lang);
        var installed = new InstalledAppsRegistry().GetInstalledApps();
        var launchers = LauncherSources.Discover(installed);
        var ctx = new ClassificationContext { Games = LauncherSources.AllGames(launchers), Apps = new InstalledAppIndex(installed), Exe = new ExeInfoProvider(!args.Contains("--no-sig")) };
        var managed = store.Folders.Children(null).Select(f => f.Name).ToList();
        var scan = new ShortcutScanner(new ShellLinkReader()).Scan(DesktopLocations.ForScan(managed));
        new ShortcutSync(store).Apply(scan);
        var results = new ClassificationService(engine, ctx).ClassifyAll(scan.Items);
        return new PipelineResult(settings, lang, pack, launchers, installed, scan, results, DesktopLocations.UserDesktop());
    }
}
