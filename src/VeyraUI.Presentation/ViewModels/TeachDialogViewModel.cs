using VeyraUI.Core.Recognition;
using VeyraUI.Core.Text;

namespace VeyraUI.Presentation.ViewModels;

/// <summary>"Teach VeyraUI what this shortcut is" — also used to choose a folder for something that has no folder yet.</summary>
public sealed class TeachDialogViewModel : DialogViewModel
{
    private string _app, _publisher, _platform, _category;
    private NamedOption<EntryKind?> _kind;
    private NamedOption<TeachScope> _scope;
    private NamedOption<long?> _folder;

    public TeachDialogViewModel(AppServices s, ClassifiedShortcut item)
    {
        Item = item; var r = item.Result;
        Title = AppServices.T("TeachTitle"); ConfirmText = AppServices.T("TeachConfirm"); CancelText = AppServices.T("Cancel");
        FileName = item.Shortcut.FileName;
        _app = r.AppName ?? Path.GetFileNameWithoutExtension(item.Shortcut.FileName);
        _publisher = r.PublisherName ?? ""; _platform = r.PlatformName ?? ""; _category = r.CategoryName ?? "";

        KindOptions = [new(AppServices.T("KindAuto"), null), new(AppServices.T("Kind_Program"), EntryKind.Program), new(AppServices.T("Kind_Game"), EntryKind.Game),
                       new(AppServices.T("Kind_Launcher"), EntryKind.Launcher), new(AppServices.T("Kind_WebApp"), EntryKind.WebApp)];
        ScopeOptions = [new(AppServices.T("ScopeThis"), TeachScope.ThisShortcut), new(AppServices.T("ScopeExe"), TeachScope.SameExecutable), new(AppServices.T("ScopeFolder"), TeachScope.SameFolder)];
        var folders = new List<NamedOption<long?>> { new(AppServices.T("FolderNone"), null) };
        void Walk(IReadOnlyList<Backend.FolderInfo> nodes) { foreach (var n in nodes) { folders.Add(new(string.Join("/", n.Path), n.Node.Id)); Walk(n.Children); } }
        Walk(s.Backend.GetFolderTree());
        FolderOptions = folders;
        _kind = KindOptions[0]; _scope = ScopeOptions[0]; _folder = FolderOptions[0];

        var langCategories = s.Backend.Pack.Categories.Select(c => c.NameFor(Loc.Instance.Language));
        CategoryChoices = langCategories.Concat(s.Backend.Store.Categories.List().Select(c => c.Name)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        EvidenceLines = r.Evidence.Take(5).Select(e => $"{e.Code}: {e.Detail}").ToList();
    }

    public ClassifiedShortcut Item { get; }
    public string FileName { get; }
    public IReadOnlyList<NamedOption<EntryKind?>> KindOptions { get; }
    public IReadOnlyList<NamedOption<TeachScope>> ScopeOptions { get; }
    public IReadOnlyList<NamedOption<long?>> FolderOptions { get; }
    public IReadOnlyList<string> CategoryChoices { get; }
    public IReadOnlyList<string> EvidenceLines { get; }
    public bool HasEvidence => EvidenceLines.Count > 0;

    public string AppName { get => _app; set { if (Set(ref _app, value)) RaiseCanConfirm(); } }
    public string PublisherName { get => _publisher; set { if (Set(ref _publisher, value)) RaiseCanConfirm(); } }
    public string PlatformName { get => _platform; set { if (Set(ref _platform, value)) RaiseCanConfirm(); } }
    public string CategoryName { get => _category; set { if (Set(ref _category, value)) RaiseCanConfirm(); } }
    public NamedOption<EntryKind?> SelectedKind { get => _kind; set => Set(ref _kind, value); }
    public NamedOption<TeachScope> SelectedScope { get => _scope; set => Set(ref _scope, value); }
    public NamedOption<long?> SelectedFolder { get => _folder; set { if (Set(ref _folder, value)) RaiseCanConfirm(); } }

    private string _newFolder = "";
    /// <summary>Optional path of a folder to create in the list (not on disk); wins over the combo box.</summary>
    public string NewFolderPath { get => _newFolder; set { if (Set(ref _newFolder, value)) RaiseCanConfirm(); } }

    public override bool CanConfirm => !string.IsNullOrWhiteSpace(_newFolder) || new[] { _app, _publisher, _platform, _category }.Any(x => !string.IsNullOrWhiteSpace(x)) || _folder.Value != null;

    public TeachInput ToInput()
    {
        static string? N(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return new TeachInput(N(_app), N(_publisher), N(_platform), N(_category), _kind.Value, _folder.Value, _scope.Value);
    }
}
