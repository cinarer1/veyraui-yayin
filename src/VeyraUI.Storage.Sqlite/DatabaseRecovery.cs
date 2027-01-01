using System.Globalization;
using VeyraUI.Core;
using VeyraUI.Core.Storage;

namespace VeyraUI.Storage.Sqlite;

public sealed record RecoveryResult(string KeptAs, string? RestoredFrom);

/// <summary>Brings back a damaged database. The damaged file is renamed and kept, never deleted.</summary>
public static class DatabaseRecovery
{
    private static readonly string[] Parts = ["", "-wal", "-shm"];

    /// <summary>Call only after opening failed with <see cref="StoreError.Corrupt"/> and with the database closed.</summary>
    public static RecoveryResult Recover(string databasePath, string backupDirectory, DateTimeOffset now)
    {
        var kept = $"{databasePath}.corrupt-{now.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}";
        foreach (var part in Parts)
            if (File.Exists(databasePath + part)) File.Move(databasePath + part, kept + part);

        var backups = Directory.Exists(backupDirectory)
            ? new DirectoryInfo(backupDirectory).GetFiles("veyraui-*.db").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name).ToList()
            : new List<FileInfo>();
        foreach (var backup in backups)
        {
            File.Copy(backup.FullName, databasePath, overwrite: true);
            try
            {
                SqliteStore.Open(databasePath, new SqliteStoreOptions { BackupDirectory = backupDirectory }).Dispose();
                return new RecoveryResult(kept, backup.FullName);
            }
            catch (StoreException)   // this backup is unusable too: try an older one
            {
                foreach (var part in Parts) File.Delete(databasePath + part);   // only our own copy of the backup
            }
        }
        return new RecoveryResult(kept, null);   // the next start creates an empty database
    }
}
