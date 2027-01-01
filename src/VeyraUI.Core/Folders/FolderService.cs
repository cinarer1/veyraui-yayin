using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Folders;

public sealed record FolderTreeNode(FolderNode Node, IReadOnlyList<FolderTreeNode> Children);
public sealed record TemplateResult(int Created, int AlreadyExisting);
public sealed record TemplatePreviewItem(string Path, bool Exists);

public static class FolderPaths
{
    /// <summary>Conservative limit that leaves room for a file name (Windows MAX_PATH is 260).</summary>
    public const int MaxFolderPathLength = 200;

    public static string FullPath(string desktopRoot, IEnumerable<string> segments)
    {
        var p = Path.Combine([desktopRoot, .. segments]);
        if (p.Length > MaxFolderPathLength)
            throw new VeyraUIException(VeyraUIError.PathTooLong, $"Folder path is longer than {MaxFolderPathLength} characters.");
        return p;
    }
}

/// <summary>All folder-tree business rules. Works on any <see cref="IStore"/>.</summary>
public sealed class FolderService(IStore store, Func<DateTimeOffset>? clock = null)
{
    public const int MaxDepth = 8;
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);

    private T Tx<T>(Func<T> f)
    {
        T result = default!;
        store.InTransaction(() => result = f());
        return result;
    }

    public FolderNode Create(long? parentId, string name)
    {
        name = FolderNaming.Clean(name);
        FolderNaming.Validate(name);
        return Tx(() =>
        {
            var all = store.Folders.List();
            var byId = all.ToDictionary(f => f.Id);
            if (parentId is { } p && !byId.ContainsKey(p))
                throw new VeyraUIException(VeyraUIError.FolderNotFound, "Parent folder not found.");
            if (Depth(byId, parentId) + 1 > MaxDepth)
                throw new VeyraUIException(VeyraUIError.TooDeep, $"Folders can be nested at most {MaxDepth} levels deep.");
            EnsureUnique(all, parentId, name, exceptId: null);
            var order = all.Where(f => f.ParentId == parentId).Select(f => f.SortOrder).DefaultIfEmpty(-1).Max() + 1;
            try { return store.Folders.Add(new FolderNode(0, parentId, name, order, null, _now())); }
            catch (StoreException e) when (e.Kind == StoreError.UniqueViolation) { throw Duplicate(name); }
        });
    }

    public FolderNode Rename(long id, string newName)
    {
        newName = FolderNaming.Clean(newName);
        FolderNaming.Validate(newName);
        return Tx(() =>
        {
            var all = store.Folders.List();
            var node = all.FirstOrDefault(f => f.Id == id) ?? throw NotFound();
            EnsureUnique(all, node.ParentId, newName, exceptId: id);
            var updated = node with { Name = newName };
            try { store.Folders.Update(updated); }
            catch (StoreException e) when (e.Kind == StoreError.UniqueViolation) { throw Duplicate(newName); }
            return updated;
        });
    }

    public FolderNode SetIcon(long id, long? assetId)
    {
        var node = store.Folders.Get(id) ?? throw NotFound();
        if (assetId is { } a && store.Assets.Get(a) == null) throw new VeyraUIException(VeyraUIError.InvalidName, "Logo record not found.");
        var updated = node with { IconAssetId = assetId };
        store.Folders.Update(updated);
        return updated;
    }

    public FolderNode Move(long id, long? newParentId)
    {
        return Tx(() =>
        {
            var all = store.Folders.List();
            var byId = all.ToDictionary(f => f.Id);
            var node = byId.GetValueOrDefault(id) ?? throw NotFound();
            if (newParentId is { } np)
            {
                if (!byId.ContainsKey(np)) throw new VeyraUIException(VeyraUIError.FolderNotFound, "Target folder not found.");
                if (np == id || IsDescendant(byId, np, id))
                    throw new VeyraUIException(VeyraUIError.CycleDetected, "A folder cannot be moved into itself or one of its subfolders.");
            }
            if (Depth(byId, newParentId) + 1 + Height(all, id) > MaxDepth)
                throw new VeyraUIException(VeyraUIError.TooDeep, $"Folders can be nested at most {MaxDepth} levels deep.");
            EnsureUnique(all, newParentId, node.Name, exceptId: id);
            var order = all.Where(f => f.ParentId == newParentId && f.Id != id).Select(f => f.SortOrder).DefaultIfEmpty(-1).Max() + 1;
            var updated = node with { ParentId = newParentId, SortOrder = order };
            try { store.Folders.Update(updated); }
            catch (StoreException e) when (e.Kind == StoreError.UniqueViolation) { throw Duplicate(node.Name); }
            return updated;
        });
    }

    /// <summary>Deletes an EMPTY folder only (no subfolders, no assigned shortcuts). Nothing is ever deleted implicitly.</summary>
    public void Delete(long id) => Tx(() =>
    {
        if (store.Folders.Get(id) == null) throw NotFound();
        if (store.Folders.Children(id).Count > 0 || store.Shortcuts.ByFolder(id).Count > 0)
            throw new VeyraUIException(VeyraUIError.FolderNotEmpty, "Folder still contains subfolders or shortcuts.");
        // Bindings and taught rules that point at this folder become meaningless; clean them up in the same transaction.
        foreach (var b in store.FolderBindings.ByFolder(id)) store.FolderBindings.Delete(b.Id);
        foreach (var r in store.UserRules.List().Where(r => r.FolderId == id)) store.UserRules.Update(r with { FolderId = null });
        try { store.Folders.Delete(id); }
        catch (StoreException e) when (e.Kind == StoreError.ForeignKeyViolation)
        { throw new VeyraUIException(VeyraUIError.FolderNotEmpty, "Folder is still referenced."); }
        return 0;
    });

    public void Reorder(long? parentId, IReadOnlyList<long> orderedIds) => Tx(() =>
    {
        var siblings = store.Folders.Children(parentId).ToDictionary(f => f.Id);
        if (orderedIds.Count != siblings.Count || orderedIds.Distinct().Count() != orderedIds.Count || orderedIds.Any(i => !siblings.ContainsKey(i)))
            throw new VeyraUIException(VeyraUIError.ReorderMismatch, "The new order must list exactly the existing sibling folders.");
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var f = siblings[orderedIds[i]];
            if (f.SortOrder != i) store.Folders.Update(f with { SortOrder = i });
        }
        return 0;
    });

    public IReadOnlyList<FolderTreeNode> GetTree()
    {
        var all = store.Folders.List();
        var lookup = all.ToLookup(f => f.ParentId);
        IReadOnlyList<FolderTreeNode> Build(long? parent) => lookup[parent]
            .OrderBy(f => f.SortOrder).ThenBy(f => Names.Key(f.Name), StringComparer.Ordinal)
            .Select(f => new FolderTreeNode(f, Build(f.Id))).ToList();
        return Build(null);
    }

    public IReadOnlyList<string> GetSegments(long id)
    {
        var byId = store.Folders.List().ToDictionary(f => f.Id);
        var segs = new List<string>();
        var cur = byId.GetValueOrDefault(id) ?? throw NotFound();
        while (true)
        {
            segs.Add(cur.Name);
            if (cur.ParentId is not { } p) break;
            cur = byId[p];
        }
        segs.Reverse();
        return segs;
    }

    /// <summary>Finds a folder by names from the root ("Oyunlar/Steam" → ["Oyunlar","Steam"]). Case-insensitive.</summary>
    public FolderNode? FindByPath(IEnumerable<string> segments)
    {
        long? parent = null;
        FolderNode? found = null;
        foreach (var seg in segments)
        {
            var key = Names.Key(seg);
            found = store.Folders.Children(parent).FirstOrDefault(f => Names.Key(f.Name) == key);
            if (found == null) return null;
            parent = found.Id;
        }
        return found;
    }

    public string GetFullPath(string desktopRoot, long id) => FolderPaths.FullPath(desktopRoot, GetSegments(id));

    public IReadOnlyList<TemplatePreviewItem> PreviewTemplate(FolderTemplate t)
    {
        var all = store.Folders.List();
        var result = new List<TemplatePreviewItem>();
        void Walk(long? parent, string prefix, IEnumerable<TemplateFolder> items)
        {
            foreach (var it in items)
            {
                var key = Names.Key(it.Name);
                var found = all.FirstOrDefault(f => f.ParentId == parent && Names.Key(f.Name) == key);
                var path = prefix.Length == 0 ? it.Name : prefix + "/" + it.Name;
                result.Add(new TemplatePreviewItem(path, found != null));
                Walk(found?.Id, path, it.Children);
            }
        }
        Walk(null, "", t.Roots);
        return result;
    }

    /// <summary>Creates the template's folders in the database; folders that already exist (same name, same parent) are reused.</summary>
    public TemplateResult ApplyTemplate(FolderTemplate t)
    {
        var created = 0;
        var existing = 0;
        Tx(() =>
        {
            void Walk(long? parent, IEnumerable<TemplateFolder> items)
            {
                foreach (var it in items)
                {
                    var key = Names.Key(it.Name);
                    var found = store.Folders.Children(parent).FirstOrDefault(f => Names.Key(f.Name) == key);
                    long id;
                    if (found != null) { existing++; id = found.Id; }
                    else { id = Create(parent, it.Name).Id; created++; }
                    Walk(id, it.Children);
                }
            }
            Walk(null, t.Roots);
            return 0;
        });
        return new TemplateResult(created, existing);
    }

    // ---- helpers ----
    private static VeyraUIException NotFound() => new(VeyraUIError.FolderNotFound, "Folder not found.");
    private static VeyraUIException Duplicate(string name) => new(VeyraUIError.DuplicateName, $"A folder named '{name}' already exists here.");

    private static void EnsureUnique(IReadOnlyList<FolderNode> all, long? parentId, string name, long? exceptId)
    {
        var key = Names.Key(name);
        if (all.Any(f => f.ParentId == parentId && f.Id != exceptId && Names.Key(f.Name) == key)) throw Duplicate(name);
    }

    private static int Depth(Dictionary<long, FolderNode> byId, long? id)
    {
        var d = 0;
        while (id is { } i) { d++; id = byId[i].ParentId; }
        return d;
    }

    private static bool IsDescendant(Dictionary<long, FolderNode> byId, long candidate, long ancestor)
    {
        long? cur = candidate;
        while (cur is { } c)
        {
            if (c == ancestor) return true;
            cur = byId[c].ParentId;
        }
        return false;
    }

    private static int Height(IReadOnlyList<FolderNode> all, long id)
    {
        var kids = all.Where(f => f.ParentId == id).ToList();
        return kids.Count == 0 ? 0 : 1 + kids.Max(k => Height(all, k.Id));
    }
}
