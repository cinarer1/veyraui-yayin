using VeyraUI.Core.RemoteRules;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.Presentation.Rules;

public interface IRulePackDownloader { Task<byte[]> DownloadAsync(string url); }

/// <summary>HTTPS only, with a size limit. Trust comes from the signature, not from the server.</summary>
public sealed class HttpRulePackDownloader : IRulePackDownloader
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<byte[]> DownloadAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("The rules address must use https.");
        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while ((n = await stream.ReadAsync(chunk, timeout.Token)) > 0)
        {
            if (buffer.Length + n > SignedPack.MaxBytes) throw new InvalidOperationException("The rules file is too large.");
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }
}

/// <summary>The "recognition list" panel: download on request, show what changes, install after a yes.</summary>
public sealed class RulesViewModel : ObservableObject
{
    private readonly AppServices _s;
    private readonly IRulePackDownloader _downloader;

    public RulesViewModel(AppServices services, IRulePackDownloader downloader)
    {
        _s = services; _downloader = downloader;
        CheckCommand = new AsyncRelayCommand(CheckAsync,
#if STORE_MSIX
            () => false,
#else
            () => _s.Backend.RulesChannel.Configured,
#endif
            _s.ReportError);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync, () => _s.Backend.RemotePacks.InstalledVersion > 0, _s.ReportError);
        _s.OnLanguageChanged(() => Raise(nameof(StatusText)));
    }

    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }
    public bool HasDownload => _s.Backend.RemotePacks.InstalledVersion > 0;

    public string StatusText
    {
        get
        {
            var v = _s.Backend.RemotePacks.InstalledVersion;
            var text = v > 0 ? AppServices.F("RulesDownloaded", v) : AppServices.T("RulesBuiltin");
            return _s.Backend.RulesChannel.Configured ? text : text + " " + AppServices.T("RulesNoChannel");
        }
    }

#if STORE_MSIX
    private Task CheckAsync() => Task.CompletedTask;
#else
    private async Task CheckAsync()
    {
        var bytes = await _downloader.DownloadAsync(_s.Backend.RulesChannel.Url!);
        PackOffer offer;
        try { offer = _s.Backend.RemotePacks.Preview(bytes); }
        catch (PackRejectedException e)
        {
            var key = e.Reason switch
            {
                PackRejection.NotNewer => "RulesUpToDate", PackRejection.BadSignature => "RulesBadSignature",
                PackRejection.NeedsNewerApp => "RulesNeedNewerApp", _ => "RulesInvalid",
            };
            _s.NotifyKey(key, e.Reason == PackRejection.NotNewer ? ToastKind.Success : ToastKind.Error);
            return;
        }
        var lines = new List<string> { AppServices.F("RulesOffer", offer.Version, offer.NewApps, offer.ChangedApps, offer.Platforms), AppServices.T("RulesOfferNote") };
        if (!await _s.ConfirmAsync("RulesInstallTitle", lines, "RulesInstallButton")) return;
        _s.Backend.RemotePacks.Install(offer);
        await ChangedAsync("RulesInstalled");
    }
#endif

    private async Task RemoveAsync()
    {
        if (!await _s.ConfirmAsync("RulesRemoveTitle", [AppServices.T("RulesRemoveConfirm")], "Delete", danger: true)) return;
        _s.Backend.RemotePacks.Remove();
        await ChangedAsync("RulesRemoved");
    }

    private async Task ChangedAsync(string toast)
    {
        _s.Backend.ReloadPack();
        Raise(nameof(StatusText)); Raise(nameof(HasDownload));
        RemoveCommand.RaiseCanExecuteChanged();
        _s.NotifyKey(toast, ToastKind.Success);
        await _s.RefreshAsync();
    }
}
