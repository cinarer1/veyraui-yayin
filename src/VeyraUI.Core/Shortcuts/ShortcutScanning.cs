using System.Security.Cryptography;
using System.Text;
using VeyraUI.Core.Model;

namespace VeyraUI.Core.Shortcuts;

public sealed record ShortcutData(string? Target, string? Arguments, string? WorkingDir, string? IconPath, int IconIndex, string? Description, bool HasIdList);

/// <summary>Reads .lnk files. The real implementation uses Windows COM (VeyraUI.Windows); tests use a fake.</summary>
public interface IShortcutReader
{
    /// <summary>Throws if the file cannot be parsed.</summary>
    ShortcutData ReadLnk(string path);
}

public sealed record ScanLocation(string Name, string Directory, bool IsShared = false, bool Recursive = false);

public sealed record ScannedShortcut(
    string Path, string FileName, ShortcutKind Kind, string Location, bool IsShared,
    string? Target, string? Arguments, string? WorkingDir, string? IconPath, int IconIndex, string? Url,
    string Fingerprint, bool TargetMissing, bool NoTarget);

public sealed record ScanProblem(string Path, string Message);

public sealed record ScanResult(
    IReadOnlyList<ScannedShortcut> Items,
    IReadOnlyList<ScanProblem> Problems,
    IReadOnlyList<string> ScannedLocations,
    IReadOnlyList<string> UnavailableLocations);

public static class ShortcutFingerprint
{
    /// <summary>
    /// Identity of "what this shortcut launches": same target AND same arguments → same fingerprint.
    /// Different arguments are different shortcuts on purpose.
    /// </summary>
    public static string Compute(ShortcutKind kind, string? target, string? args, string? url, string fileName, string? iconPath)
    {
        string basis;
        if (kind == ShortcutKind.Url) basis = "url|" + (url ?? "").Trim().ToLowerInvariant();
        else if (!string.IsNullOrWhiteSpace(target)) basis = "lnk|" + PathUtil.Key(target) + "|" + PathUtil.NormalizeArgs(args);
        else basis = "lnk-notarget|" + Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant() + "|" + PathUtil.Key(iconPath); // e.g. packaged (MSIX) apps
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(basis)))[..32].ToLowerInvariant();
    }
}

/// <summary>Enumerates shortcut files. Never throws for a single bad file: problems are collected instead.</summary>
public sealed class ShortcutScanner(IShortcutReader reader, Func<string, bool>? exists = null)
{
    private readonly Func<string, bool> _exists = exists ?? (p => File.Exists(p) || Directory.Exists(p));

    public ScanResult Scan(IEnumerable<ScanLocation> locations)
    {
        var items = new List<ScannedShortcut>();
        var problems = new List<ScanProblem>();
        var scanned = new List<string>();
        var unavailable = new List<string>();

        foreach (var loc in locations)
        {
            if (!Directory.Exists(loc.Directory)) { unavailable.Add(loc.Name); continue; }

            List<string> files;
            try
            {
                var opts = new EnumerationOptions
                {
                    RecurseSubdirectories = loc.Recursive,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
                };
                files = Directory.EnumerateFiles(loc.Directory, "*", opts)
                    .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".lnk" or ".url")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception e)
            {
                problems.Add(new ScanProblem(loc.Directory, e.Message));
                unavailable.Add(loc.Name);
                continue;
            }

            scanned.Add(loc.Name);
            foreach (var f in files)
            {
                try { items.Add(Build(f, loc)); }
                catch (Exception e) { problems.Add(new ScanProblem(f, e.Message)); }
            }
        }
        return new ScanResult(items, problems, scanned.Distinct().ToList(), unavailable.Distinct().ToList());
    }

    private ScannedShortcut Build(string file, ScanLocation loc)
    {
        var name = Path.GetFileName(file);
        if (Path.GetExtension(file).Equals(".url", StringComparison.OrdinalIgnoreCase))
        {
            var u = UrlFile.Parse(File.ReadAllText(file));
            var fp = ShortcutFingerprint.Compute(ShortcutKind.Url, null, null, u.Url, name, u.IconFile);
            return new ScannedShortcut(file, name, ShortcutKind.Url, loc.Name, loc.IsShared, null, null, null, u.IconFile, u.IconIndex, u.Url, fp, false, false);
        }

        var d = reader.ReadLnk(file);
        var noTarget = string.IsNullOrWhiteSpace(d.Target);
        var fingerprint = ShortcutFingerprint.Compute(ShortcutKind.Lnk, d.Target, d.Arguments, null, name, d.IconPath);
        return new ScannedShortcut(file, name, ShortcutKind.Lnk, loc.Name, loc.IsShared, d.Target, d.Arguments, d.WorkingDir, d.IconPath, d.IconIndex, null,
            fingerprint, !noTarget && !_exists(d.Target!), noTarget);
    }
}
