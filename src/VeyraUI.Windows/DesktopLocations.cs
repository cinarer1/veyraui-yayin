using System.Runtime.InteropServices;
using VeyraUI.Core.Model;
using VeyraUI.Core.Shortcuts;

namespace VeyraUI.Windows;

public sealed class WindowsDesktopLocations : IDesktopLocations
{
    public string UserDesktop => DesktopLocations.UserDesktop();
    public string? SharedDesktop => DesktopLocations.SharedDesktop();
}

public static class DesktopLocations
{
    private static readonly Guid Desktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    private static readonly Guid PublicDesktop = new("C4AA340D-F20F-4863-AFEF-F87EF2E6BA25");

    private static string? Known(Guid id)
    {
        var hr = Native.SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p);
        if (hr != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Native.CoTaskMemFree(p); }
    }

    /// <summary>The user's real desktop folder (follows OneDrive "Known Folder Move" redirection).</summary>
    public static string UserDesktop() => Known(Desktop) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string? SharedDesktop() => Known(PublicDesktop);

    /// <summary>User desktop (top level only), public desktop (top level only), and every top-level managed folder (recursive).</summary>
    public static IReadOnlyList<ScanLocation> ForScan(IEnumerable<string> managedRootFolderNames)
    {
        var desk = UserDesktop();
        var list = new List<ScanLocation> { new(ShortcutLocations.UserDesktop, desk) };
        var pub = SharedDesktop();
        if (pub != null) list.Add(new ScanLocation(ShortcutLocations.PublicDesktop, pub, IsShared: true));
        list.AddRange(managedRootFolderNames.Select(n => new ScanLocation(ShortcutLocations.Managed, Path.Combine(desk, n), Recursive: true)));
        return list;
    }
}
