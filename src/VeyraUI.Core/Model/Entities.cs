namespace VeyraUI.Core.Model;

public enum ShortcutKind { Lnk, Url }
public enum ShortcutStatus { Present, Missing }

/// <summary>Well-known values of <see cref="ShortcutRecord.Location"/>.</summary>
public static class ShortcutLocations
{
    public const string UserDesktop = "UserDesktop";
    public const string PublicDesktop = "PublicDesktop";
    /// <summary>Inside a folder that VeyraUI manages (a subfolder tree of the user's desktop).</summary>
    public const string Managed = "Managed";
}

public static class Sources
{
    public const string Builtin = "builtin";
    public const string Pack = "pack";
    public const string User = "user";
}

public sealed record Asset(long Id, string Kind, string FileName, string Sha256, DateTimeOffset CreatedUtc);

/// <summary>A software publisher/vendor (Adobe, Microsoft, Valve). Independent of <see cref="Platform"/>.</summary>
public sealed record Publisher(long Id, string Name, string Source, long? IconAssetId, DateTimeOffset CreatedUtc);

/// <summary>A game platform / store / launcher (Steam, Epic Games). May optionally point to its operator publisher.</summary>
public sealed record Platform(long Id, string Name, long? PublisherId, string Source, long? IconAssetId, DateTimeOffset CreatedUtc);

/// <summary>A usage category (Design, Office, Development). Flat list; separate from the folder tree.</summary>
public sealed record Category(long Id, string Name, string Source, long? IconAssetId, DateTimeOffset CreatedUtc);

public sealed record AppEntry(long Id, string Name, long? PublisherId, long? PlatformId, long? CategoryId, string Source, long? IconAssetId, DateTimeOffset CreatedUtc);

/// <summary>A node of the user's folder tree. Mirrors a real folder under the desktop.</summary>
public sealed record FolderNode(long Id, long? ParentId, string Name, int SortOrder, long? IconAssetId, DateTimeOffset CreatedUtc);

public sealed record ShortcutRecord(
    long Id, string PathKey, string Path, string FileName, ShortcutKind Kind, string Location, bool IsShared,
    string Fingerprint, string? Target, string? Arguments, string? WorkingDir, string? IconPath, int IconIndex, string? Url,
    long? AppId, long? FolderId, ShortcutStatus Status, DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc);

/// <summary>A rule the user taught ("this shortcut is X"). Conditions use the same format as rule-pack conditions.</summary>
public sealed record UserRule(
    long Id, string Name, string ConditionsJson, long? PublisherId, long? PlatformId, long? CategoryId, long? AppId, long? FolderId,
    string? Kind, DateTimeOffset CreatedUtc);

public static class BindingKinds
{
    public const string Platform = "Platform", Publisher = "Publisher", Category = "Category", App = "App", Special = "Special";
    public const string SpecialLaunchers = "launchers", SpecialOtherGames = "other-games";
}

/// <summary>"Things of this kind go into that folder." Keyed by NameKey so it works for rule-pack entities and user-made ones alike.</summary>
public sealed record FolderBinding(long Id, string EntityKind, string EntityKey, long FolderId, DateTimeOffset CreatedUtc);
