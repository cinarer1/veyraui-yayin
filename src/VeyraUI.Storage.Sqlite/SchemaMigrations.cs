namespace VeyraUI.Storage.Sqlite;

public sealed record Migration(int Version, string Sql);

/// <summary>
/// Append-only list. Never edit a released migration; add a new version instead.
/// Each migration runs in its own transaction together with the user_version bump.
/// </summary>
public static class SchemaMigrations
{
    public static readonly IReadOnlyList<Migration> All = [new(1, V1), new(2, V2)];

    private const string V1 = """
        CREATE TABLE Asset (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Kind TEXT NOT NULL, FileName TEXT NOT NULL, Sha256 TEXT NOT NULL, CreatedUtc TEXT NOT NULL);

        CREATE TABLE Publisher (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, NameKey TEXT NOT NULL UNIQUE, Source TEXT NOT NULL,
            IconAssetId INTEGER REFERENCES Asset(Id), CreatedUtc TEXT NOT NULL);

        CREATE TABLE Platform (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, NameKey TEXT NOT NULL UNIQUE,
            PublisherId INTEGER REFERENCES Publisher(Id),
            Source TEXT NOT NULL, IconAssetId INTEGER REFERENCES Asset(Id), CreatedUtc TEXT NOT NULL);

        CREATE TABLE Category (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, NameKey TEXT NOT NULL UNIQUE, Source TEXT NOT NULL,
            IconAssetId INTEGER REFERENCES Asset(Id), CreatedUtc TEXT NOT NULL);

        CREATE TABLE App (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, NameKey TEXT NOT NULL,
            PublisherId INTEGER REFERENCES Publisher(Id),
            PlatformId INTEGER REFERENCES Platform(Id),
            CategoryId INTEGER REFERENCES Category(Id),
            Source TEXT NOT NULL, IconAssetId INTEGER REFERENCES Asset(Id), CreatedUtc TEXT NOT NULL);
        CREATE UNIQUE INDEX UX_App_Identity ON App(NameKey, COALESCE(PublisherId, 0), COALESCE(PlatformId, 0));

        CREATE TABLE Folder (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ParentId INTEGER REFERENCES Folder(Id),
            Name TEXT NOT NULL, NameKey TEXT NOT NULL, SortOrder INTEGER NOT NULL,
            IconAssetId INTEGER REFERENCES Asset(Id), CreatedUtc TEXT NOT NULL);
        CREATE UNIQUE INDEX UX_Folder_Sibling ON Folder(COALESCE(ParentId, 0), NameKey);

        CREATE TABLE Shortcut (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            PathKey TEXT NOT NULL UNIQUE, Path TEXT NOT NULL, FileName TEXT NOT NULL,
            Kind TEXT NOT NULL, Location TEXT NOT NULL, IsShared INTEGER NOT NULL,
            Fingerprint TEXT NOT NULL, Target TEXT, Arguments TEXT, WorkingDir TEXT,
            IconPath TEXT, IconIndex INTEGER NOT NULL, Url TEXT,
            AppId INTEGER REFERENCES App(Id), FolderId INTEGER REFERENCES Folder(Id),
            Status TEXT NOT NULL, FirstSeenUtc TEXT NOT NULL, LastSeenUtc TEXT NOT NULL);
        CREATE INDEX IX_Shortcut_Fingerprint ON Shortcut(Fingerprint);
        CREATE INDEX IX_Shortcut_Folder ON Shortcut(FolderId);

        CREATE TABLE Setting (
            SettingKey TEXT PRIMARY KEY, SettingValue TEXT NOT NULL, UpdatedUtc TEXT NOT NULL);
        """;

    // v2: taught rules (user knowledge) and folder bindings (which folder receives which platform/publisher/category).
    private const string V2 = """
        CREATE TABLE UserRule (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, ConditionsJson TEXT NOT NULL,
            PublisherId INTEGER REFERENCES Publisher(Id),
            PlatformId INTEGER REFERENCES Platform(Id),
            CategoryId INTEGER REFERENCES Category(Id),
            AppId INTEGER REFERENCES App(Id),
            FolderId INTEGER REFERENCES Folder(Id),
            Kind TEXT, CreatedUtc TEXT NOT NULL);

        CREATE TABLE FolderBinding (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            EntityKind TEXT NOT NULL, EntityKey TEXT NOT NULL,
            FolderId INTEGER NOT NULL REFERENCES Folder(Id),
            CreatedUtc TEXT NOT NULL,
            UNIQUE (EntityKind, EntityKey));
        CREATE INDEX IX_FolderBinding_Folder ON FolderBinding(FolderId);
        """;
}
