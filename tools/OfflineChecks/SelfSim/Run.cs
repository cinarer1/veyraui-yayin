using VeyraUI.Core.Model;
using VeyraUI.Storage.Sqlite;

// Exercise a real on-disk database without touching the user's application data.
var directory = Path.Combine(Path.GetTempPath(), "VeyraUI-SelfSim-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var database = Path.Combine(directory, "test.db");
    long folderId;
    using (var store = SqliteStore.Open(database))
    {
        var root = store.Folders.Add(new FolderNode(0, null, "Oyunlar", 0, null, DateTimeOffset.UtcNow));
        folderId = root.Id;
        var child = store.Folders.Add(new FolderNode(0, folderId, "Steam", 0, null, DateTimeOffset.UtcNow));
        if (child.Id <= 0 || store.Folders.Children(folderId).Count != 1)
            throw new InvalidOperationException("Folder hierarchy was not saved.");
    }
    using (var store = SqliteStore.Open(database))
    {
        if (store.Folders.Get(folderId)?.Name != "Oyunlar" || store.Folders.Children(folderId).Count != 1)
            throw new InvalidOperationException("Folder hierarchy did not survive reopening.");
    }
    Console.WriteLine("Disk database persistence: PASS");
    return 0;
}
finally
{
    Directory.Delete(directory, recursive: true);
}
