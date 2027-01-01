using System.Windows;
using VeyraUI.App.Services;
using VeyraUI.Presentation;

namespace VeyraUI.App;

public partial class DialogWindow : Window
{
    public DialogWindow(DialogViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.CloseRequested += () => { try { DialogResult = vm.Accepted; } catch (InvalidOperationException) { Close(); } };
        SourceInitialized += (_, _) => DwmHelper.Apply(this, ThemeManager.IsDark);
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (DataContext is DialogViewModel { CanConfirm: true } vm) { vm.Accepted = true; DialogResult = true; }
    }
}
