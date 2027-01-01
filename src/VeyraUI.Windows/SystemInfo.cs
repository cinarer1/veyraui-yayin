using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace VeyraUI.Windows;

public static class SystemInfo
{
    public static bool IsElevated()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        catch (Exception) { return false; }
    }

    public static object Describe() => new
    {
        Os = RuntimeInformation.OSDescription, OsArchitecture = RuntimeInformation.OSArchitecture.ToString(), ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
        Runtime = RuntimeInformation.FrameworkDescription, Culture = CultureInfo.CurrentCulture.Name, UiCulture = CultureInfo.CurrentUICulture.Name,
        Elevated = IsElevated(), Is64BitProcess = Environment.Is64BitProcess,
    };
}
