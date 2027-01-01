using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Editing;

public enum EntityType { Publisher, Platform, App }

public sealed record EntityInfo(long Id, EntityType Type, string Name, long? PublisherId, string? PublisherName, long? LogoAssetId, int RuleCount);

/// <summary>
/// Edits the user's own publisher / platform / app records. The built-in rule pack is never touched.
/// Publisher and platform stay separate things; a platform may merely point to its operator publisher.
/// </summary>
public sealed class EntityEditor(IStore store, RulePack pack, AssetStore assets, Func<DateTimeOffset>? clock = null)
{
    public const int MaxName = 80;
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);

    public IReadOnlyList<EntityInfo> List(EntityType type)
    {
        var publishers = store.Publishers.List().ToDictionary(p => p.Id, p => p.Name);
        var rules = store.UserRules.List();
        EntityInfo Info(long id, string name, long? pub, long? logo, Func<UserRule, long?> pick)
            => new(id, type, name, pub, pub is { } p ? publishers.GetValueOrDefault(p) : null, logo, rules.Count(r => pick(r) == id));
        IEnumerable<EntityInfo> all = type switch
        {
            EntityType.Publisher => store.Publishers.List().Select(x => Info(x.Id, x.Name, null, x.IconAssetId, r => r.PublisherId)),
            EntityType.Platform => store.Platforms.List().Select(x => Info(x.Id, x.Name, x.PublisherId, x.IconAssetId, r => r.PlatformId)),
            _ => store.Apps.List().Select(x => Info(x.Id, x.Name, x.PublisherId, x.IconAssetId, r => r.AppId)),
        };
        return all.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public long Add(EntityType type, string name)
    {
        name = Clean(name);
        if (type == EntityType.App ? store.Apps.FindByName(name).Any(a => a.PublisherId == null && a.PlatformId == null) : Exists(type, name, 0))
            throw Duplicate();
        return type switch
        {
            EntityType.Publisher => store.Publishers.Add(new Publisher(0, name, Sources.User, null, _now())).Id,
            EntityType.Platform => store.Platforms.Add(new Platform(0, name, null, Sources.User, null, _now())).Id,
            _ => store.Apps.Add(new AppEntry(0, name, null, null, null, Sources.User, null, _now())).Id,
        };
    }

    /// <summary>Renames a record. A folder link that used the old name follows, unless the old name is also a built-in one.</summary>
    public void Rename(EntityType type, long id, string name)
    {
        name = Clean(name);
        store.InTransaction(() =>
        {
            string old;
            switch (type)
            {
                case EntityType.Publisher:
                    var pu = store.Publishers.Get(id) ?? throw Missing();
                    if (Exists(type, name, id)) throw Duplicate();
                    old = pu.Name; store.Publishers.Update(pu with { Name = name });
                    break;
                case EntityType.Platform:
                    var pl = store.Platforms.Get(id) ?? throw Missing();
                    if (Exists(type, name, id)) throw Duplicate();
                    old = pl.Name; store.Platforms.Update(pl with { Name = name });
                    break;
                default:
                    var app = store.Apps.Get(id) ?? throw Missing();
                    if (store.Apps.FindByName(name).Any(a => a.Id != id && a.PublisherId == app.PublisherId && a.PlatformId == app.PlatformId)) throw Duplicate();
                    old = app.Name; store.Apps.Update(app with { Name = name });
                    break;
            }
            MoveBinding(type, old, name);
        });
    }

    /// <summary>Links a platform or app to a publisher (null removes the link).</summary>
    public void SetPublisher(EntityType type, long id, long? publisherId)
    {
        if (publisherId is { } p && store.Publishers.Get(p) == null) throw Missing();
        if (type == EntityType.Platform) store.Platforms.Update((store.Platforms.Get(id) ?? throw Missing()) with { PublisherId = publisherId });
        else if (type == EntityType.App)
        {
            var app = store.Apps.Get(id) ?? throw Missing();
            if (store.Apps.FindByName(app.Name).Any(a => a.Id != id && a.PublisherId == publisherId && a.PlatformId == app.PlatformId)) throw Duplicate();
            store.Apps.Update(app with { PublisherId = publisherId });
        }
        else throw new ArgumentException("A publisher has no publisher.", nameof(type));
    }

    /// <summary>Refuses to delete a record that a rule or another record still refers to.</summary>
    public void Delete(EntityType type, long id)
    {
        var used = type switch
        {
            EntityType.Publisher => store.UserRules.List().Any(r => r.PublisherId == id) || store.Platforms.List().Any(x => x.PublisherId == id) || store.Apps.List().Any(x => x.PublisherId == id),
            EntityType.Platform => store.UserRules.List().Any(r => r.PlatformId == id) || store.Apps.List().Any(x => x.PlatformId == id),
            _ => store.UserRules.List().Any(r => r.AppId == id) || store.Shortcuts.List().Any(x => x.AppId == id),
        };
        if (used) throw new VeyraUIException(VeyraUIError.EntityInUse, "The record is still in use.");
        if (type == EntityType.Publisher) store.Publishers.Delete(id);
        else if (type == EntityType.Platform) store.Platforms.Delete(id);
        else store.Apps.Delete(id);
    }

    /// <summary>Stores a logo for the record. Throws if the file is not a readable image; nothing on the desktop changes.</summary>
    public void SetLogo(EntityType type, long id, byte[] data, string fileName)
    {
        _ = ImageLoader.Load(data);
        var asset = assets.Add(data, "logo", fileName).Id;
        SetLogoId(type, id, asset);
    }

    public void ClearLogo(EntityType type, long id) => SetLogoId(type, id, null);

    /// <summary>The stored logo bytes, or null if the record has none.</summary>
    public byte[]? ReadLogo(EntityInfo e) => e.LogoAssetId is { } a && store.Assets.Get(a) is { } asset ? assets.Read(asset) : null;

    /// <summary>The folder linked to this record, if any.</summary>
    public long? LinkedFolder(EntityInfo e) => store.FolderBindings.FindByEntity(Kind(e.Type), Names.Key(e.Name))?.FolderId;

    private void SetLogoId(EntityType type, long id, long? asset)
    {
        if (type == EntityType.Publisher) store.Publishers.Update((store.Publishers.Get(id) ?? throw Missing()) with { IconAssetId = asset });
        else if (type == EntityType.Platform) store.Platforms.Update((store.Platforms.Get(id) ?? throw Missing()) with { IconAssetId = asset });
        else store.Apps.Update((store.Apps.Get(id) ?? throw Missing()) with { IconAssetId = asset });
    }

    private void MoveBinding(EntityType type, string oldName, string newName)
    {
        var oldKey = Names.Key(oldName); var newKey = Names.Key(newName);
        if (oldKey == newKey || IsBuiltin(type, oldKey)) return;
        var b = store.FolderBindings.FindByEntity(Kind(type), oldKey);
        if (b == null || store.FolderBindings.FindByEntity(Kind(type), newKey) != null) return;
        store.FolderBindings.Delete(b.Id);
        store.FolderBindings.Add(b with { Id = 0, EntityKey = newKey });
    }

    private bool IsBuiltin(EntityType type, string key) => type switch
    {
        EntityType.Publisher => pack.Publishers.Any(p => Names.Key(p.Name) == key),
        EntityType.Platform => pack.Platforms.Any(p => Names.Key(p.Name) == key),
        _ => pack.Apps.Any(a => Names.Key(a.Name) == key),
    };

    private static string Kind(EntityType t) => t switch { EntityType.Publisher => BindingKinds.Publisher, EntityType.Platform => BindingKinds.Platform, _ => BindingKinds.App };

    private bool Exists(EntityType type, string name, long exceptId) => type == EntityType.Publisher
        ? store.Publishers.FindByName(name) is { } p && p.Id != exceptId
        : store.Platforms.FindByName(name) is { } q && q.Id != exceptId;

    private static string Clean(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > MaxName || name.Any(char.IsControl)) throw new VeyraUIException(VeyraUIError.InvalidName, "Invalid name.");
        return name;
    }

    private static VeyraUIException Duplicate() => new(VeyraUIError.DuplicateName, "A record with that name exists.");
    private static VeyraUIException Missing() => new(VeyraUIError.EntityNotFound, "Record not found.");
}
