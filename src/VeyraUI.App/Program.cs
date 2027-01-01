using VeyraUI.App.Services;
#if !STORE_MSIX
using VeyraUI.App.Updates;
using Velopack;
#endif

namespace VeyraUI.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
#if !STORE_MSIX
        // Velopack must run before WPF.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)   // an update is installed only when the user clicks
            .OnBeforeUninstallFastCallback(_ => new StartupRegistration().RemoveIfOwn())
            .Run();
        if (UpdateSelfTest.TryRun(args)) return;
#endif

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
