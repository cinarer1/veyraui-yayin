using VeyraUI.Core.Reporting;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.Presentation;

public sealed class ReportDialogViewModel : DialogViewModel
{
    private string _description = "", _email = "";
    private bool _includeDiagnostics = true;

    public ReportDialogViewModel()
    {
        Title = AppServices.T("ReportButton"); ConfirmText = AppServices.T("ReportPreview"); CancelText = AppServices.T("Cancel");
    }

    public string Description { get => _description; set { if (Set(ref _description, value)) RaiseCanConfirm(); } }
    public string Email { get => _email; set { if (Set(ref _email, value)) RaiseCanConfirm(); } }
    public bool IncludeDiagnostics { get => _includeDiagnostics; set => Set(ref _includeDiagnostics, value); }
    public override bool CanConfirm => _description.Trim().Length >= 10 && BugReport.IsValidEmail(_email);
}
