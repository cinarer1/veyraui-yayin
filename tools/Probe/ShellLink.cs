using System.Runtime.InteropServices;
using System.Text;

namespace VeyraUI.Probe;

public sealed record ShellLinkData(string? Target, string? Arguments, string? WorkingDir, string? IconPath, int IconIndex, string? Description, int ShowCmd, bool HasIdList);

public static class ShellLink
{
    private const uint SLGP_RAWPATH = 0x4;

    public static ShellLinkData Read(string lnkPath)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            ((IPersistFile)link).Load(lnkPath, 0); // STGM_READ; deliberately no Resolve() (it can search disks / show UI)
            string Get(Action<StringBuilder> f) { var sb = new StringBuilder(4096); f(sb); return sb.ToString(); }

            var target = Get(sb => link.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH));
            var args = Get(sb => link.GetArguments(sb, sb.Capacity));
            var wd = Get(sb => link.GetWorkingDirectory(sb, sb.Capacity));
            var desc = Get(sb => link.GetDescription(sb, sb.Capacity));
            var iconIdx = 0;
            var icon = Get(sb => link.GetIconLocation(sb, sb.Capacity, out iconIdx));
            link.GetShowCmd(out var show);
            link.GetIDList(out var pidl);
            var hasIdList = pidl != IntPtr.Zero;
            if (hasIdList) Marshal.FreeCoTaskMem(pidl);

            static string? N(string s) => s.Length == 0 ? null : Environment.ExpandEnvironmentVariables(s);
            return new ShellLinkData(N(target), N(args), N(wd), N(icon), iconIdx, desc.Length == 0 ? null : desc, show, hasIdList);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    public static void Create(string lnkPath, string target, string? args, string? workingDir, string? iconPath, int iconIndex, string? description)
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
