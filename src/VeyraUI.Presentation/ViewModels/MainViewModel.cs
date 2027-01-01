using System.Collections.ObjectModel;
using VeyraUI.Core.Settings;

namespace VeyraUI.Presentation.ViewModels;

/// <summary>A sidebar entry. Its title follows the UI language.</summary>
public sealed class NavItem : ObservableObject
{
    public NavItem(string key, string titleKey, string glyph, PageViewModel page, AppServices services)
    { Key = key; TitleKey = titleKey; Glyph = glyph; Page = page; services.OnLanguageChanged(() => Raise(nameof(Title))); }
    public string Key { get; }
    public string TitleKey { get; }
    public string Glyph { get; }
    public PageViewModel Page { get; }
    public string Title => Loc.Instance[TitleKey];
}

public sealed class MainViewModel : ObservableObject
{
    private NavItem? _selected;
    private object? _currentPage;
    private WizardViewModel? _wizard;

    public MainViewModel(AppServices services)
    {
        Services = services;
        Overview = new OverviewViewModel(services, this);
        Organize = new OrganizeViewModel(services);
        Categories = new CategoriesViewModel(services);
        Platforms = new PlatformsViewModel(services);
        Settings = new SettingsViewModel(services);
        NavItems = new ObservableCollection<NavItem>
        {
            new("overview", "NavOverview", "\uE80F", Overview, services), new("organize", "NavOrganize", "\uE8FD", Organize, services),
            new("categories", "NavCategories", "\uE8B7", Categories, services), new("platforms", "NavPlatforms", "\uE71D", Platforms, services),
            new("settings", "NavSettings", "\uE713", Settings, services),
        };
        NavigateCommand = new AsyncRelayCommand(async p => { if (p is NavItem n) await NavigateAsync(n.Key); }, null, services.ReportError);
        RefreshCommand = new AsyncRelayCommand(() => services.RefreshAsync(), null, services.ReportError);
        services.SnapshotChanged += () => { foreach (var n in NavItems) n.Page.OnSnapshotChanged(); };
    }

    public AppServices Services { get; }
    public OverviewViewModel Overview { get; }
    public OrganizeViewModel Organize { get; }
    public CategoriesViewModel Categories { get; }
    public PlatformsViewModel Platforms { get; }
    public SettingsViewModel Settings { get; }
    public ObservableCollection<NavItem> NavItems { get; }
    public AsyncRelayCommand NavigateCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }

    public NavItem? Selected { get => _selected; set { if (Set(ref _selected, value)) { CurrentPage = value?.Page; if (value != null) _ = value.Page.OnShownAsync(); } } }
    public object? CurrentPage { get => _currentPage; private set => Set(ref _currentPage, value); }
    public WizardViewModel? Wizard { get => _wizard; private set { if (Set(ref _wizard, value)) Raise(nameof(IsWizardOpen)); Raise(nameof(IsWizardClosed)); } }
    public bool IsWizardOpen => _wizard != null;
    public bool IsWizardClosed => !IsWizardOpen;

    /// <summary>Opens the first-run assistant again (also used by the screenshot mode).</summary>
    public void OpenWizard() => Wizard = new WizardViewModel(Services, () => { Wizard = null; return Task.CompletedTask; });

    public void CloseWizard() => Wizard = null;

    public Task NavigateAsync(string key)
    {
        Selected = NavItems.First(n => n.Key == key);
        return Task.CompletedTask;
    }

    /// <summary>Start-up: apply language, show the first-run wizard if needed, otherwise scan right away.</summary>
    public async Task InitializeAsync()
    {
        Loc.Instance.SetLanguage(Services.Settings.Language);
        Selected = NavItems[0];
        try
        {
            if (!Services.Settings.FirstRunCompleted)
            {
                await Services.RefreshAsync();
                Wizard = new WizardViewModel(Services, async () => { Wizard = null; await NavigateAsync("organize"); });
                return;
            }
            await Services.RefreshAsync();
        }
        catch (Exception e) { Services.ReportError(e); }
    }
}
