using VeyraUI.Core.Recognition;
using Microsoft.Win32;

namespace VeyraUI.Windows;

/// <summary>Reads the "Programs and Features" records (Uninstall keys) of this machine and the current user.</summary>
public sealed class InstalledAppsRegistry : IInstalledAppsSource
{
    public IReadOnlyList<InstalledApp> GetInstalledApps()
    {
        var list = new List<InstalledApp>();
        Read(list, RegistryHive.LocalMachine, RegistryView.Registry64);
        Read(list, RegistryHive.LocalMachine, RegistryView.Registry32);
        Read(list, RegistryHive.CurrentUser, RegistryView.Default);
        return list
            .GroupBy(a => (a.Name, a.Version, Loc: a.InstallLocation?.ToLowerInvariant()))
            .Select(g => g.First()).ToList();
    }

    private static void Read(List<InstalledApp> into, RegistryHive hive, RegistryView view)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var root = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) return;
            foreach (var sub in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(sub);
                    var name = k?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (k!.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    string? Exp(object? v) => v is string s && s.Length > 0 ? Environment.ExpandEnvironmentVariables(s) : null;
                    into.Add(new InstalledApp(name, k.GetValue("Publisher") as string, k.GetValue("DisplayVersion") as string,
                        Exp(k.GetValue("InstallLocation")), Exp(k.GetValue("DisplayIcon"))));
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }
}
