using VeyraUI.Core.Model;

namespace VeyraUI.Core.Shortcuts;

public interface IDesktopLocations
{
    /// <summary>The user's real desktop folder (follows OneDrive redirection on Windows).</summary>
    string UserDesktop { get; }
    string? SharedDesktop { get; }
}

public static class DesktopLocationsBuilder
{
    /// <summary>User desktop (top level only), shared desktop (top level only) and every top-level managed folder (recursive).</summary>
    public static IReadOnlyList<ScanLocation> ForScan(IDesktopLocations d, IEnumerable<string> managedRootFolderNames)
    {
        var list = new List<ScanLocation> { new(ShortcutLocations.UserDesktop, d.UserDesktop) };
        if (d.SharedDesktop != null) list.Add(new ScanLocation(ShortcutLocations.PublicDesktop, d.SharedDesktop, IsShared: true));
        list.AddRange(managedRootFolderNames.Select(n => new ScanLocation(ShortcutLocations.Managed, Path.Combine(d.UserDesktop, n), Recursive: true)));
        return list;
    }
}
