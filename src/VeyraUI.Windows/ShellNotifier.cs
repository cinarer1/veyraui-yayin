using VeyraUI.Core.Icons;

namespace VeyraUI.Windows;

/// <summary>Tells Explorer a folder changed. Level 1 was enough in the Phase 0 experiments (icons appeared immediately).</summary>
public sealed class ShellNotifier : IShellNotifier
{
    public void FolderChanged(string folderPath)
    {
        try
        {
            Native.SHChangeNotifyPath(Native.SHCNE_UPDATEITEM, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, folderPath, null);
            var parent = Path.GetDirectoryName(folderPath);
            if (parent != null) Native.SHChangeNotifyPath(Native.SHCNE_UPDATEDIR, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, parent, null);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { /* icons still apply after the next refresh */ }
    }

    /// <summary>Last resort if an icon does not refresh: forces Explorer to rebuild its association/icon state.</summary>
    public static void HardRefresh() => Native.SHChangeNotifyNone(Native.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
}
