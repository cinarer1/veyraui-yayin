using System.Windows;
using System.Windows.Input;
using VeyraUI.App.Services;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmHelper.Apply(this, ThemeManager.IsDark);
        PreviewKeyDown += OnShortcutKey;
    }

    // Ctrl+1..5 switches pages, F5 scans again
    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.IsWizardOpen || vm.Services.IsBusy) return;
        var index = e.Key - Key.D1;
        if (Keyboard.Modifiers == ModifierKeys.Control && index >= 0 && index < vm.NavItems.Count) vm.Selected = vm.NavItems[index];
        else if (e.Key == Key.F5 && vm.RefreshCommand.CanExecute(null)) vm.RefreshCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    /// <summary>Starts scanning (and shows the first-run assistant if needed). Not called in screenshot mode.</summary>
    public void StartUp()
    {
        var started = false;
        Loaded += async (_, _) =>
        {
            if (started || DataContext is not MainViewModel vm) return;
            started = true;
            try { await vm.InitializeAsync(); }
            finally { _ready.TrySetResult(); }
        };
    }

    /// <summary>Completes after the first scan of a window that has been shown.</summary>
    public Task Ready => _ready.Task;

    private readonly TaskCompletionSource _ready = new();
}
