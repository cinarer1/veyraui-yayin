using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.Presentation.Updates;

public enum UpdateSupport { Ready, NoSource, NotInstalled }

public interface IUpdateService
{
    UpdateSupport Support { get; }
    string CurrentVersion { get; }
    /// <summary>The newer version's number, or null when up to date.</summary>
    Task<string?> CheckAsync();
    /// <summary>Downloads what <see cref="CheckAsync"/> found; progress is the real percentage.</summary>
    Task DownloadAsync(Action<int> progress);
    /// <summary>Arranges for the downloaded version to be installed once this process has ended, then restarted.</summary>
    void ApplyAfterExit();
}

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

/// <summary>The update panel. Nothing is downloaded or installed without a click.</summary>
public sealed class UpdateViewModel : ObservableObject
{
    private readonly AppServices _s;
    private readonly IUpdateService _service;
    private readonly Action _quit;
    private UpdateState _state;
    private string _newVersion = "", _error = "";
    private int _percent;

    public UpdateViewModel(AppServices services, IUpdateService service, Action quit)
    {
        _s = services; _service = service; _quit = quit;
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => Supported && State is not (UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready), _s.ReportError);
        DownloadCommand = new AsyncRelayCommand(DownloadAsync, () => State == UpdateState.Available, _s.ReportError);
        InstallCommand = new AsyncRelayCommand(InstallAsync, () => State == UpdateState.Ready, _s.ReportError);
        _s.OnLanguageChanged(RaiseAll);
    }

    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand DownloadCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }

    public bool Supported => _service.Support == UpdateSupport.Ready;
    public UpdateState State { get => _state; private set { if (Set(ref _state, value)) RaiseAll(); } }
    public int Percent { get => _percent; private set { if (Set(ref _percent, value)) Raise(nameof(StatusText)); } }
    public bool CanDownload => State == UpdateState.Available;
    public bool IsDownloading => State == UpdateState.Downloading;
    public bool CanInstall => State == UpdateState.Ready;
    public string VersionNumber => _service.CurrentVersion;
    public string VersionText => AppServices.F("VersionText", _service.CurrentVersion);

    public string StatusText => _service.Support switch
    {
        UpdateSupport.NoSource => AppServices.T("UpdateNoSource"),
        UpdateSupport.NotInstalled => AppServices.T("UpdateNotInstalled"),
        _ => State switch
        {
            UpdateState.Checking => AppServices.T("UpdateChecking"),
            UpdateState.UpToDate => AppServices.T("UpdateUpToDate"),
            UpdateState.Available => AppServices.F("UpdateAvailable", _newVersion),
            UpdateState.Downloading => AppServices.F("UpdateDownloading", Percent),
            UpdateState.Ready => AppServices.F("UpdateReady", _newVersion),
            UpdateState.Failed => AppServices.F("ErrorGeneric", _error),
            _ => AppServices.T("UpdateIdle"),
        },
    };

    /// <summary>The optional check at start-up: only tells; returns the version that was found.</summary>
    public async Task<string?> CheckQuietlyAsync()
    {
        if (!Supported || State is not (UpdateState.Idle or UpdateState.UpToDate)) return null;
        await CheckAsync();
        if (State == UpdateState.Failed) State = UpdateState.Idle;   // being offline at start-up is not news
        return State == UpdateState.Available ? _newVersion : null;
    }

    private async Task CheckAsync()
    {
        State = UpdateState.Checking;
        try
        {
            var found = await _service.CheckAsync();
            _newVersion = found ?? "";
            State = found == null ? UpdateState.UpToDate : UpdateState.Available;
        }
        catch (Exception e) { Fail(e); }
    }

    private async Task DownloadAsync()
    {
        Percent = 0;
        State = UpdateState.Downloading;
        try
        {
            await _service.DownloadAsync(p => _s.Dispatcher.Post(() => Percent = Math.Clamp(p, 0, 100)));
            State = UpdateState.Ready;
        }
        catch (Exception e) { Fail(e); }
    }

    private async Task InstallAsync()
    {
        if (_s.IsBusy) return;
        if (!await _s.ConfirmAsync("UpdateInstallTitle", [AppServices.F("UpdateInstallConfirm", _newVersion)], "UpdateInstallButton")) return;
        _service.ApplyAfterExit();
        _quit();
    }

    private void Fail(Exception e) { _error = e.Message; State = UpdateState.Failed; }

    private void RaiseAll()
    {
        foreach (var p in new[] { nameof(StatusText), nameof(VersionText), nameof(CanDownload), nameof(IsDownloading), nameof(CanInstall) }) Raise(p);
        CheckCommand.RaiseCanExecuteChanged(); DownloadCommand.RaiseCanExecuteChanged(); InstallCommand.RaiseCanExecuteChanged();
    }
}
