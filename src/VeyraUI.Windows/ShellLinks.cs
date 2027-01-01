using System.Runtime.InteropServices;
using System.Text;
using VeyraUI.Core.Shortcuts;

namespace VeyraUI.Windows;

/// <summary>Reads .lnk files through the Windows Shell COM API (target, arguments, working dir, icon).</summary>
public sealed class ShellLinkReader : IShortcutReader
{
    private const uint SLGP_RAWPATH = 0x4;

    public ShortcutData ReadLnk(string path)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            ((IPersistFile)link).Load(path, 0);   // STGM_READ; no Resolve(): it can search disks or show UI

            static string Get(Action<StringBuilder> f) { var sb = new StringBuilder(4096); f(sb); return sb.ToString(); }
            var target = Get(sb => link.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH));
            var args = Get(sb => link.GetArguments(sb, sb.Capacity));
            var wd = Get(sb => link.GetWorkingDirectory(sb, sb.Capacity));
            var desc = Get(sb => link.GetDescription(sb, sb.Capacity));
            var iconIdx = 0;
            var icon = Get(sb => link.GetIconLocation(sb, sb.Capacity, out iconIdx));
            link.GetIDList(out var pidl);
            var hasIdList = pidl != IntPtr.Zero;
            if (hasIdList) Marshal.FreeCoTaskMem(pidl);

            static string? N(string s) => s.Length == 0 ? null : Environment.ExpandEnvironmentVariables(s);
            return new ShortcutData(N(target), N(args), N(wd), N(icon), iconIdx, desc.Length == 0 ? null : desc, hasIdList);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }
}

public static class ShellLinkWriter
{
    /// <summary>Creates a .lnk. Used by self-tests and (later) by features that need to author shortcuts.</summary>
    public static void Create(string lnkPath, string target, string? args = null, string? workingDir = null, string? iconPath = null, int iconIndex = 0, string? description = null)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            link.SetPath(target);
            if (args != null) link.SetArguments(args);
            if (workingDir != null) link.SetWorkingDirectory(workingDir);
            if (iconPath != null) link.SetIconLocation(iconPath, iconIndex);
            if (description != null) link.SetDescription(description);
            ((IPersistFile)link).Save(lnkPath, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }
}
