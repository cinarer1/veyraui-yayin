using Velopack;

// same calls as VeyraUI.App/Program.cs, which needs WPF and cannot be built here
internal static class HookCheck
{
    public static void Run() => VelopackApp.Build().SetAutoApplyOnStartup(false).OnBeforeUninstallFastCallback(_ => { }).Run();
}
