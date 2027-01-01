using VeyraUI.Core.Icons;
using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Folders;

public sealed record FolderDeleteResult(bool DiskFolderRemoved, bool DiskFolderKept);

/// <summary>
/// Rename / move / delete of folders that may already exist on the desktop. The database tree, the real folder and the stored
/// shortcut paths always change together, so a later scan finds everything exactly where the database says it is.
/// </summary>
public sealed class FolderRelocator(IStore store, string desktopRoot)
{
    private readonly FolderService _svc = new(store);

    public FolderNode Rename(long id, string newName)
    {
        var node = store.Folders.Get(id) ?? throw new VeyraUIException(VeyraUIError.FolderNotFound, "Folder not found.");
        var oldPath = _svc.GetFullPath(desktopRoot, id);
        FolderNode updated = node;
        store.InTransaction(() =>
        {
            updated = _svc.Rename(id, newName);
            ApplyDisk(oldPath, _svc.GetFullPath(desktopRoot, id));
        });
        return updated;
    }

    public FolderNode Move(long id, long? newParentId)
    {
        var oldPath = _svc.GetFullPath(desktopRoot, id);
        FolderNode updated = null!;
        store.InTransaction(() =>
        {
            updated = _svc.Move(id, newParentId);
            ApplyDisk(oldPath, _svc.GetFullPath(desktopRoot, id));
        });
        return updated;
    }

    /// <summary>Deletes an EMPTY folder node. The real folder is removed only if it holds nothing but VeyraUI's own icon files.</summary>
    public FolderDeleteResult Delete(long id)
    {
        var path = _svc.GetFullPath(desktopRoot, id);
        _svc.Delete(id);                                   // throws if it still has subfolders or shortcuts
        if (!Directory.Exists(path)) return new(false, false);
        var onlyOurs = Directory.EnumerateFileSystemEntries(path).All(e =>
        {
            var n = Path.GetFileName(e);
            return n.StartsWith(FolderIconService.Prefix, StringComparison.OrdinalIgnoreCase) || n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
        });
        if (!onlyOurs) return new(false, true);
        new FolderIconService(new NullShellNotifier()).Remove(path);
        SafeRemove(path);
        return new(true, false);
    }

    private void ApplyDisk(string oldPath, string newPath)
    {
        if (!Directory.Exists(oldPath) || string.Equals(oldPath, newPath, StringComparison.Ordinal)) return;
        var caseOnly = string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (Directory.Exists(newPath) || File.Exists(newPath)))
            throw new VeyraUIException(VeyraUIError.DuplicateName, "Something with that name already exists on the desktop.");

        var parent = Path.GetDirectoryName(newPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        try
        {
            if (caseOnly) { var tmp = oldPath + ".veyraui-tmp"; Directory.Move(oldPath, tmp); Directory.Move(tmp, newPath); }
            else Directory.Move(oldPath, newPath);
            RewriteShortcutPaths(oldPath, newPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!Directory.Exists(oldPath) && Directory.Exists(newPath)) { try { Directory.Move(newPath, oldPath); } catch (Exception) { } }
            throw new VeyraUIException(VeyraUIError.DuplicateName, "The folder on the desktop could not be renamed or moved: " + e.Message);
        }
    }

    private void RewriteShortcutPaths(string oldPath, string newPath)
    {
        var prefix = oldPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        foreach (var rec in store.Shortcuts.List().Where(s => s.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            var moved = Path.Combine(newPath, rec.Path[prefix.Length..]);
            store.Shortcuts.Update(rec with { Path = moved, PathKey = PathUtil.Key(moved) });
        }
    }

    private static void SafeRemove(string path)
    {
        try { Directory.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* leave it; harmless */ }
    }
}
