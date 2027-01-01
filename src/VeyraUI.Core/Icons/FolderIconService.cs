using System.Security.Cryptography;

namespace VeyraUI.Core.Icons;

/// <summary>Tells Explorer a folder changed (Windows: SHChangeNotify). Tests use <see cref="NullShellNotifier"/>.</summary>
public interface IShellNotifier { void FolderChanged(string folderPath); }
public sealed class NullShellNotifier : IShellNotifier { public void FolderChanged(string folderPath) { } }

public sealed record FolderIconState(bool HasVeyraUIIcon, string? IconFile, bool IniPresent, bool FolderReadOnly, string? IniIconResource);

/// <summary>
/// Gives a folder a custom icon the portable way ("method A"): the .ico lives INSIDE the folder (hidden) and desktop.ini refers to it
/// by a RELATIVE path, so the icon survives moving, copying, renaming and USB sticks. The icon file name contains a content hash,
/// so a changed logo is a new path and Explorer's path-keyed icon cache cannot show the old picture.
/// </summary>
public sealed class FolderIconService(IShellNotifier notifier)
{
    public const string Prefix = "veyraui-icon-";
    private const string Section = ".ShellClassInfo";
    private static bool IsOwnedIcon(string? name)
    {
        if (name == null || !name.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return false;
        var prefix = name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? Prefix
            : name.StartsWith(LegacyCompatibility.IconPrefix, StringComparison.OrdinalIgnoreCase) ? LegacyCompatibility.IconPrefix : null;
        if (prefix == null || name.Length != prefix.Length + 14) return false;
        return name.AsSpan(prefix.Length, 10).ToString().All(Uri.IsHexDigit);
    }

    private static IEnumerable<string> OwnedIcons(string folder)
        => Directory.EnumerateFiles(folder, "*.ico").Where(f => IsOwnedIcon(Path.GetFileName(f)));

    public string Apply(string folder, byte[] ico)
    {
        var fileName = $"{Prefix}{Convert.ToHexString(SHA256.HashData(ico))[..10].ToLowerInvariant()}.ico";
        var iconPath = Path.Combine(folder, fileName);

        if (!File.Exists(iconPath) || new FileInfo(iconPath).Length != ico.Length) { Unprotect(iconPath); File.WriteAllBytes(iconPath, ico); }
        Protect(iconPath);

        var iniPath = Path.Combine(folder, "desktop.ini");
        var ini = File.Exists(iniPath) ? DesktopIni.Parse(File.ReadAllBytes(iniPath)) : DesktopIni.Empty();
        ini.Set(Section, "IconResource", fileName + ",0");
        Unprotect(iniPath);
        File.WriteAllBytes(iniPath, ini.ToBytes());
        Protect(iniPath);

        TrySetAttr(folder, a => a | FileAttributes.ReadOnly);   // Explorer only reads desktop.ini of read-only/system folders

        foreach (var old in OwnedIcons(folder).Where(f => !Path.GetFileName(f).Equals(fileName, StringComparison.OrdinalIgnoreCase)))
        { Unprotect(old); File.Delete(old); }

        notifier.FolderChanged(folder);
        return fileName;
    }

    /// <summary>Removes only what VeyraUI added. Other desktop.ini content (names, other icons settings) is left untouched.</summary>
    public bool Remove(string folder)
    {
        var changed = false;
        var iniPath = Path.Combine(folder, "desktop.ini");
        if (File.Exists(iniPath))
        {
            var ini = DesktopIni.Parse(File.ReadAllBytes(iniPath));
            if (IsOwnedIcon(ini.Get(Section, "IconResource")?.Split(',')[0]))
            {
                ini.Remove(Section, "IconResource");
                Unprotect(iniPath);
                if (ini.HasKeys) { File.WriteAllBytes(iniPath, ini.ToBytes()); Protect(iniPath); }
                else { File.Delete(iniPath); TrySetAttr(folder, a => a & ~FileAttributes.ReadOnly); }
                changed = true;
            }
        }
        foreach (var f in OwnedIcons(folder).ToList()) { Unprotect(f); File.Delete(f); changed = true; }
        if (changed) notifier.FolderChanged(folder);
        return changed;
    }

    public FolderIconState Inspect(string folder)
    {
        var iniPath = Path.Combine(folder, "desktop.ini");
        string? res = null;
        if (File.Exists(iniPath)) try { res = DesktopIni.Parse(File.ReadAllBytes(iniPath)).Get(Section, "IconResource"); } catch (IOException) { }
        var file = res?.Split(',')[0];
        var has = IsOwnedIcon(file) && File.Exists(Path.Combine(folder, file!));
        var ro = false; try { ro = File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly); } catch (IOException) { }
        return new FolderIconState(has, file, File.Exists(iniPath), ro, res);
    }

    private static void Protect(string path) => TryFile(path, FileAttributes.Hidden | FileAttributes.System);
    private static void Unprotect(string path) { if (File.Exists(path)) TryFile(path, FileAttributes.Normal); }
    private static void TryFile(string path, FileAttributes a) { try { File.SetAttributes(path, a); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { } }
    private static void TrySetAttr(string folder, Func<FileAttributes, FileAttributes> f)
    { try { File.SetAttributes(folder, f(File.GetAttributes(folder))); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
