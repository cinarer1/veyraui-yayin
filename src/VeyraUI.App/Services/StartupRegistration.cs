using VeyraUI.Presentation.Background;
using Microsoft.Win32;

namespace VeyraUI.App.Services;

/// <summary>"Start with Windows" as a per-user Run entry (no administrator rights needed).</summary>
internal sealed class StartupRegistration(string valueName = "VeyraUI") : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string Command => $"\"{Environment.ProcessPath}\" --background";

    public void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(valueName, Command);
        else key.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// <summary>For uninstall: removes the entry only if it starts this installation.</summary>
    public void RemoveIfOwn()
    {
        if (Environment.ProcessPath is { } exe && Read()?.Contains(exe, StringComparison.OrdinalIgnoreCase) == true) Set(false);
    }

    public string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(valueName) as string;
    }
}
