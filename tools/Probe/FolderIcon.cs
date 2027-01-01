using System.Security.Cryptography;
using System.Text;

namespace VeyraUI.Probe;

public enum IconPlacement { InsideFolder, External }

public static class FolderIcon
{
    /// <summary>
    /// Applies an .ico to a folder using desktop.ini. The icon file name contains a content hash, so changing the logo
    /// always produces a NEW path — Explorer caches icons by path, so a new name sidesteps stale-cache problems.
    /// </summary>
    public static string Apply(string folder, byte[] ico, IconPlacement placement, string externalStore, int notifyLevel = 1)
    {
        var hash = Convert.ToHexString(SHA256.HashData(ico))[..10].ToLowerInvariant();
        var fileName = $"do-icon-{hash}.ico";
        var iconDir = placement == IconPlacement.InsideFolder ? folder : externalStore;
        Directory.CreateDirectory(iconDir);
        var iconPath = Path.Combine(iconDir, fileName);

        if (!File.Exists(iconPath)) File.WriteAllBytes(iconPath, ico);
        File.SetAttributes(iconPath, FileAttributes.Hidden | FileAttributes.System);

        var iniPath = Path.Combine(folder, "desktop.ini");
        if (File.Exists(iniPath)) File.SetAttributes(iniPath, FileAttributes.Normal);

        var iconRes = placement == IconPlacement.InsideFolder ? fileName : iconPath;
        var ini = "[.ShellClassInfo]\r\nIconResource=" + iconRes + ",0\r\n";
        File.WriteAllText(iniPath, ini, new UnicodeEncoding(false, true)); // UTF-16 LE with BOM
        File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);

        File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.ReadOnly); // required for Explorer to read desktop.ini

        if (placement == IconPlacement.InsideFolder) // drop icons from earlier versions of this logo
            foreach (var old in Directory.EnumerateFiles(folder, "do-icon-*.ico").Where(f => !f.EndsWith(fileName, StringComparison.OrdinalIgnoreCase)))
            { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }

        Notify(folder, notifyLevel);
        return iconPath;
    }

    public static void Remove(string folder)
    {
        var iniPath = Path.Combine(folder, "desktop.ini");
        if (File.Exists(iniPath))
        {
            var text = File.ReadAllText(iniPath);
            if (text.Contains("do-icon-", StringComparison.OrdinalIgnoreCase)) // only touch files we created
            {
                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
            }
        }
        foreach (var old in Directory.EnumerateFiles(folder, "do-icon-*.ico")) { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }
        File.SetAttributes(folder, File.GetAttributes(folder) & ~FileAttributes.ReadOnly);
        Notify(folder, 1);
    }

    public static void Notify(string folder, int level)
    {
        Native.SHChangeNotifyPath(Native.SHCNE_UPDATEITEM, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, folder, null);
        var parent = Path.GetDirectoryName(folder);
        if (parent != null) Native.SHChangeNotifyPath(Native.SHCNE_UPDATEDIR, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, parent, null);
        if (level >= 2) Native.SHChangeNotifyPath(Native.SHCNE_ATTRIBUTES, Native.SHCNF_PATHW | Native.SHCNF_FLUSH, folder, null);
        if (level >= 3) Native.SHChangeNotifyNone(Native.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
    }
}
