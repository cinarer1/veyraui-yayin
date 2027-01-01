using System.Runtime.InteropServices;

namespace VeyraUI.Probe;

public static class KnownFolders
{
    private static readonly Guid Desktop_ = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    private static readonly Guid PublicDesktop_ = new("C4AA340D-F20F-4863-AFEF-F87EF2E6BA25");

    private static string? Get(Guid id)
    {
        var hr = Native.SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p);
        if (hr != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Native.CoTaskMemFree(p); }
    }

    /// <summary>The real current desktop (follows OneDrive Known Folder Move redirection).</summary>
    public static string Desktop() => Get(Desktop_) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string? PublicDesktop() => Get(PublicDesktop_);
    public static string LegacyDesktop() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");
}
