using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

/// <summary>Where a shortcut should go. Never executed here: it only becomes a move after the user confirms a plan.</summary>
public sealed record PlacementSuggestion(
    long? FolderId, IReadOnlyList<string>? FolderPath, string Reason, bool NeedsUserChoice,
    string? NewSubfolderName = null, long? NewSubfolderParentId = null);

public sealed class PlacementPlanner
{
    private readonly Dictionary<long, FolderNode> _folders;
    private readonly Dictionary<(string Kind, string Key), long> _bindings;
    private readonly bool _turkish, _demoFolders;

    public PlacementPlanner(IStore store, bool turkish, bool suggestDemoFolder)
    {
        _folders = store.Folders.List().ToDictionary(f => f.Id);
        _bindings = store.FolderBindings.List().ToDictionary(b => (b.EntityKind, b.EntityKey), b => b.FolderId);
        _turkish = turkish; _demoFolders = suggestDemoFolder;
    }

    // Names are stored by NameKey; the few "special" slots (launchers, other-games) use their literal slot name.
    private long? Bound(string kind, string? name)
    {
        if (name == null) return null;
        var key = kind == BindingKinds.Special ? name : Names.Key(name);
        return _bindings.TryGetValue((kind, key), out var id) && _folders.ContainsKey(id) ? id : null;
    }

    private IReadOnlyList<string> PathOf(long id)
    {
        var segs = new List<string>();
        for (long? cur = id; cur is { } c; cur = _folders[c].ParentId) segs.Add(_folders[c].Name);
        segs.Reverse();
        return segs;
    }

    private PlacementSuggestion At(long folderId, string reason, string? newSub = null) =>
        new(folderId, PathOf(folderId), reason, false, newSub, newSub == null ? null : folderId);

    private static PlacementSuggestion Ask(string reason) => new(null, null, reason, true);

    public PlacementSuggestion Suggest(Classification c, string displayName)
    {
        if (c.UserFolderId is { } uf && _folders.ContainsKey(uf)) return At(uf, "folder chosen in a rule you taught");
        if (c.IsUnknown) return Ask("not recognised with enough confidence");

        switch (c.Kind)
        {
            case EntryKind.Launcher:
                return Bound(BindingKinds.Special, BindingKinds.SpecialLaunchers) is { } l ? At(l, "launchers folder") : Ask("launcher: choose where launchers go");

            case EntryKind.Game:
                if (Bound(BindingKinds.Platform, c.PlatformName) is { } pf)
                {
                    if (_demoFolders && DemoDetector.IsDemo(displayName))
                    {
                        var demoNames = new[] { Names.Key("Demolar"), Names.Key("Demos") };
                        var child = _folders.Values.FirstOrDefault(f => f.ParentId == pf && demoNames.Contains(Names.Key(f.Name)));
                        if (child != null) return At(child.Id, "demo / prologue game");
                        return At(pf, "demo / prologue game (a 'Demos' subfolder can be created)", _turkish ? "Demolar" : "Demos");
                    }
                    return At(pf, $"platform: {c.PlatformName}");
                }
                return Bound(BindingKinds.Special, BindingKinds.SpecialOtherGames) is { } og ? At(og, "game from a platform without its own folder") : Ask("game: no folder for this platform");

            case EntryKind.WebApp:
                return Bound(BindingKinds.Category, c.CategoryName) is { } w ? At(w, "web apps") : Ask("web app: no folder chosen yet");

            default:
                var id = Bound(BindingKinds.App, c.AppName) ?? Bound(BindingKinds.Publisher, c.PublisherName) ?? Bound(BindingKinds.Category, c.CategoryName);
                if (id is { } f)
                {
                    var why = Bound(BindingKinds.App, c.AppName) != null ? $"app: {c.AppName}" : Bound(BindingKinds.Publisher, c.PublisherName) != null ? $"publisher: {c.PublisherName}" : $"category: {c.CategoryName}";
                    return At(f, why);
                }
                return Ask("no folder is bound to this app, publisher or category yet");
        }
    }

    /// <summary>
    /// Creates bindings between folders and pack entities whose names match (e.g. folder "Steam" ↔ platform Steam,
    /// folder "Adobe" ↔ publisher Adobe, folder "Tasarım" ↔ category Design). Existing bindings are never changed.
    /// </summary>
    public static int AutoBind(IStore store, RulePack pack, DateTimeOffset now)
    {
        var folders = store.Folders.List().OrderBy(f => f.Id).ToList();
        var existing = store.FolderBindings.List().Select(b => (b.EntityKind, b.EntityKey)).ToHashSet();
        var candidates = new List<(string Kind, string Key)>();
        candidates.AddRange(pack.Platforms.Select(p => (BindingKinds.Platform, Names.Key(p.Name))));
        candidates.AddRange(pack.Publishers.Select(p => (BindingKinds.Publisher, Names.Key(p.Name))));
        candidates.AddRange(pack.Categories.SelectMany(c => c.Names.Values.Select(n => (BindingKinds.Category, Names.Key(n)))));
        candidates = candidates.Distinct().ToList();
        var otherGamesKeys = new HashSet<string> { Names.Key("Diğer oyunlar"), Names.Key("Other games") };

        var created = 0;
        store.InTransaction(() =>
        {
            foreach (var f in folders)
            {
                var key = Names.Key(f.Name);
                var wanted = candidates.Where(c => c.Key == key).Select(c => (c.Kind, c.Key)).ToList();
                if (otherGamesKeys.Contains(key)) wanted.Add((BindingKinds.Special, BindingKinds.SpecialOtherGames));
                foreach (var (kind, bindKey) in wanted)
                {
                    if (!existing.Add((kind, bindKey))) continue;
                    store.FolderBindings.Add(new FolderBinding(0, kind, bindKey, f.Id, now));
                    created++;
                }
            }
        });
        return created;
    }
}

/// <summary>User-facing way to decide "which folder receives what" (launchers, a category, a publisher, a platform, one app).</summary>
public static class BindingService
{
    public static readonly string[] Kinds = ["launchers", "other-games", "platform", "publisher", "category", "app"];

    /// <summary>
    /// Binds <paramref name="kind"/>/<paramref name="name"/> to a folder given as a path ("Oyunlar/Başlatıcılar"), creating missing folder nodes
    /// (database only; real folders appear when a plan is applied). Replaces an earlier binding of the same thing.
    /// </summary>
    public static FolderBinding Set(IStore store, string kind, string? name, IEnumerable<string> folderPath, DateTimeOffset now)
    {
        kind = kind.ToLowerInvariant();
        if (!Kinds.Contains(kind)) throw new ArgumentException($"Unknown kind '{kind}'. Use: {string.Join(", ", Kinds)}.");
        var special = kind is "launchers" or "other-games";
        if (!special && string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"'{kind}' needs a name.");

        var (entityKind, key) = kind switch
        {
            "launchers" => (BindingKinds.Special, BindingKinds.SpecialLaunchers),
            "other-games" => (BindingKinds.Special, BindingKinds.SpecialOtherGames),
            "platform" => (BindingKinds.Platform, Names.Key(name)),
            "publisher" => (BindingKinds.Publisher, Names.Key(name)),
            "category" => (BindingKinds.Category, Names.Key(name)),
            _ => (BindingKinds.App, Names.Key(name)),
        };

        FolderBinding? result = null;
        store.InTransaction(() =>
        {
            var folders = new Folders.FolderService(store);
            long? parent = null; FolderNode? node = null;
            foreach (var seg in folderPath.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var k = Names.Key(seg);
                node = store.Folders.Children(parent).FirstOrDefault(f => Names.Key(f.Name) == k) ?? folders.Create(parent, seg);
                parent = node.Id;
            }
            if (node == null) throw new ArgumentException("A folder path is required.");
            var existing = store.FolderBindings.FindByEntity(entityKind, key);
            if (existing != null) store.FolderBindings.Delete(existing.Id);
            result = store.FolderBindings.Add(new FolderBinding(0, entityKind, key, node.Id, now));
        });
        return result!;
    }
}
