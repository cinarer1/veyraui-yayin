using VeyraUI.Core.Model;
using VeyraUI.Core.Shortcuts;

namespace VeyraUI.Core.Recognition;

public sealed record ExeFacts(string? Company, string? Product, string? Description, string? Signer, bool? SignatureValid);

/// <summary>Reads version info / signature of an EXE. Real implementation lives in VeyraUI.Windows.</summary>
public interface IExeInfoProvider
{
    ExeFacts? Read(string exePath);
}

public sealed record InstalledApp(string Name, string? Publisher, string? Version, string? InstallLocation, string? DisplayIcon);

public sealed record InstalledMatch(InstalledApp App, string By);   // By: "icon" (exact exe) | "location"

public interface IInstalledAppsSource
{
    IReadOnlyList<InstalledApp> GetInstalledApps();
}

/// <summary>Everything the engine knows about one shortcut. Condition fields read from here via <see cref="Get"/>.</summary>
public sealed record ShortcutFacts(
    string FileName, ShortcutKind Kind, string? Target, string? Arguments, string? WorkingDir, string? IconPath, string? Url,
    string Fingerprint, ExeFacts? Exe, InstalledMatch? Installed, GameMatch? Launcher)
{
    public string? Get(string field) => field switch
    {
        "kind" => Kind == ShortcutKind.Lnk ? "lnk" : "url",
        "fileName" => Path.GetFileNameWithoutExtension(FileName),
        "exeName" => Target is null ? null : PathUtil.FileName(Target),
        "targetPath" => Target is null ? null : PathUtil.Key(Target),
        "args" => string.IsNullOrWhiteSpace(Arguments) ? null : Arguments.Trim(),
        "workingDir" => WorkingDir is null ? null : PathUtil.Key(WorkingDir),
        "iconPath" => IconPath is null ? null : PathUtil.Key(IconPath),
        "url" => Url,
        "urlScheme" => UrlScheme(Url),
        "company" => Exe?.Company,
        "product" => Exe?.Product,
        "description" => Exe?.Description,
        "signer" => Exe?.Signer,
        "installedName" => Installed?.App.Name,
        "installedPublisher" => Installed?.App.Publisher,
        "installedLocation" => Installed?.App.InstallLocation is { } l ? PathUtil.Key(l) : null,
        "fingerprint" => Fingerprint,
        _ => null,
    };

    private static string? UrlScheme(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var i = url.IndexOf("://", StringComparison.Ordinal);
        return i > 0 ? url[..i].ToLowerInvariant() : null;
    }
}

/// <summary>
/// Finds the installed-program record a shortcut belongs to, by (1) exact DisplayIcon executable or
/// (2) the longest install folder that contains the target. Generic folders (Program Files, Windows...) never count.
/// </summary>
public sealed class InstalledAppIndex
{
    private readonly List<(string Key, InstalledApp App)> _locations = new();
    private readonly Dictionary<string, InstalledApp> _icons = new();

    public static IReadOnlyList<string> DefaultGenericRoots() => new[]
    {
        Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
        Environment.GetEnvironmentVariable("SystemRoot"), Environment.GetEnvironmentVariable("ProgramData"),
        Environment.GetEnvironmentVariable("USERPROFILE"), Environment.GetEnvironmentVariable("LOCALAPPDATA"), Environment.GetEnvironmentVariable("APPDATA"),
        @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Windows", @"C:\Windows\System32", @"C:\ProgramData", @"C:\Users",
    }.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();

    public InstalledAppIndex(IEnumerable<InstalledApp> apps, IEnumerable<string>? genericRoots = null)
    {
        var generic = (genericRoots ?? DefaultGenericRoots()).Select(PathUtil.Key).ToHashSet();
        foreach (var a in apps)
        {
            var icon = IconExe(a.DisplayIcon);
            if (icon.Length > 0) _icons.TryAdd(icon, a);

            var loc = PathUtil.Key(a.InstallLocation);
            if (loc.Length == 0 || generic.Contains(loc) || (loc.Length <= 3 && loc.EndsWith(':')) || loc.TrimEnd('\\').Length <= 2) continue;
            _locations.Add((loc.TrimEnd('\\') + "\\", a));
        }
        _locations.Sort((x, y) => y.Key.Length.CompareTo(x.Key.Length));
    }

    private static string IconExe(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon)) return "";
        var s = displayIcon.Trim();
        var comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma];
        return PathUtil.Key(s);
    }

    public InstalledMatch? Find(string? targetPath, string? iconPath = null)
    {
        foreach (var candidate in new[] { targetPath, iconPath })
        {
            var k = PathUtil.Key(candidate);
            if (k.Length > 0 && _icons.TryGetValue(k, out var byIcon)) return new InstalledMatch(byIcon, "icon");
        }
        foreach (var candidate in new[] { targetPath, iconPath })
        {
            var k = PathUtil.Key(candidate);
            if (k.Length == 0) continue;
            foreach (var (loc, app) in _locations)
                if (k.StartsWith(loc, StringComparison.Ordinal)) return new InstalledMatch(app, "location");
        }
        return null;
    }
}
