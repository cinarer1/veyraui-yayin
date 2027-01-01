using System.Reflection;
using VeyraUI.Core.RemoteRules;
using VeyraUI.Presentation.Updates;
using Velopack;
using Velopack.Sources;

namespace VeyraUI.App.Updates;

/// <summary>Updates through Velopack from the releases of the project's GitHub repository. The address is fixed at build time.</summary>
public sealed class VelopackUpdateService : IUpdateService
{
    private readonly UpdateManager? _manager;
    private UpdateInfo? _found;

    public VelopackUpdateService() : this(BuildUrl()) { }

    public VelopackUpdateService(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) { Support = UpdateSupport.NoSource; return; }
        _manager = source.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
            ? new UpdateManager(new GithubSource(source, null, false))
            : new UpdateManager(source);
        Support = _manager.IsInstalled ? UpdateSupport.Ready : UpdateSupport.NotInstalled;
    }

    public UpdateSupport Support { get; }

    public string CurrentVersion => _manager?.CurrentVersion?.ToString()
        ?? typeof(VelopackUpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "?";

    public async Task<string?> CheckAsync()
    {
        _found = await _manager!.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync(Action<int> progress) => _manager!.DownloadUpdatesAsync(_found!, progress);

    public void ApplyAfterExit() => _manager!.WaitExitThenApplyUpdates(_found!.TargetFullRelease, silent: false, restart: true);

    private static string? BuildUrl()
        => RulesChannel.UpdateAddress ?? typeof(VelopackUpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "VeyraUIUpdateUrl")?.Value;   // optional override from the build
}
