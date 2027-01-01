using VeyraUI.Core.Safety;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Folders;

/// <summary>Creates the folder tree as real (empty) folders on the desktop, journaled so it can be undone.</summary>
public static class FolderMaterializer
{
    public static IReadOnlyList<string> AllPaths(IStore store, string desktopRoot)
    {
        var svc = new FolderService(store);
        return store.Folders.List().Select(f => svc.GetFullPath(desktopRoot, f.Id)).ToList();
    }

    public static SafeMover.DirectoryBatchResult Materialize(IStore store, SafeMover journal, string desktopRoot)
        => journal.CreateDirectories(AllPaths(store, desktopRoot), "materialize folder tree");
}
