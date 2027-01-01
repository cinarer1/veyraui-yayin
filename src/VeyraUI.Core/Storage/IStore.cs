using VeyraUI.Core.Model;

namespace VeyraUI.Core.Storage;

public interface IRepository<T>
{
    /// <summary>Inserts the item (its Id is ignored) and returns it with the assigned Id.</summary>
    T Add(T item);
    T? Get(long id);
    IReadOnlyList<T> List();
    void Update(T item);
    void Delete(long id);
}

public interface INamedRepository<T> : IRepository<T>
{
    /// <summary>Case-insensitive lookup using <see cref="Text.Names.Key"/>.</summary>
    T? FindByName(string name);
}

public interface IFolderRepository : IRepository<FolderNode>
{
    IReadOnlyList<FolderNode> Children(long? parentId);
}

public interface IAppRepository : IRepository<AppEntry>
{
    IReadOnlyList<AppEntry> FindByName(string name);
}

public interface IShortcutRepository : IRepository<ShortcutRecord>
{
    ShortcutRecord? FindByPathKey(string pathKey);
    IReadOnlyList<ShortcutRecord> ByFolder(long folderId);
    IReadOnlyList<ShortcutRecord> ByFingerprint(string fingerprint);
}

public interface IUserRuleRepository : IRepository<UserRule> { }

public interface IFolderBindingRepository : IRepository<FolderBinding>
{
    FolderBinding? FindByEntity(string entityKind, string entityKey);
    IReadOnlyList<FolderBinding> ByFolder(long folderId);
}

public interface ISettingsRepository
{
    string? Get(string key);
    void Set(string key, string value);
    void Delete(string key);
}

public interface IStore : IDisposable
{
    IRepository<Asset> Assets { get; }
    INamedRepository<Publisher> Publishers { get; }
    INamedRepository<Platform> Platforms { get; }
    INamedRepository<Category> Categories { get; }
    IAppRepository Apps { get; }
    IFolderRepository Folders { get; }
    IShortcutRepository Shortcuts { get; }
    IUserRuleRepository UserRules { get; }
    IFolderBindingRepository FolderBindings { get; }
    ISettingsRepository Settings { get; }

    int SchemaVersion { get; }

    /// <summary>Runs the work atomically. Nested calls join the outer transaction. Any exception rolls everything back.</summary>
    void InTransaction(Action work);
}
