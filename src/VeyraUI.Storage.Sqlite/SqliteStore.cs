using System.Globalization;
using VeyraUI.Core;
using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;
using Microsoft.Data.Sqlite;

namespace VeyraUI.Storage.Sqlite;

public sealed class SqliteStoreOptions
{
    /// <summary>Defaults to <see cref="SchemaMigrations.All"/>. Tests can inject their own.</summary>
    public IReadOnlyList<Migration>? Migrations { get; init; }
    /// <summary>When set, an upgrade of an existing database first writes a consistent copy here.</summary>
    public string? BackupDirectory { get; init; }
    public int KeepBackups { get; init; } = 5;
    public Func<DateTimeOffset>? Clock { get; init; }
}

public sealed class SqliteStore : IStore
{
    internal readonly object Gate = new();
    private readonly SqliteConnection _conn;
    private SqliteTransaction? _tx;

    public int SchemaVersion { get; private set; }
    public IRepository<Asset> Assets { get; }
    public INamedRepository<Publisher> Publishers { get; }
    public INamedRepository<Platform> Platforms { get; }
    public INamedRepository<Category> Categories { get; }
    public IAppRepository Apps { get; }
    public IFolderRepository Folders { get; }
    public IShortcutRepository Shortcuts { get; }
    public IUserRuleRepository UserRules { get; }
    public IFolderBindingRepository FolderBindings { get; }
    public ISettingsRepository Settings { get; }

    public static SqliteStore Open(string path, SqliteStoreOptions? options = null) => new(path, options ?? new SqliteStoreOptions());
    public static SqliteStore OpenInMemory(SqliteStoreOptions? options = null) => new(":memory:", options ?? new SqliteStoreOptions());

    private SqliteStore(string path, SqliteStoreOptions o)
    {
        var inMemory = path == ":memory:";
        if (!inMemory) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _conn = new SqliteConnection(inMemory ? "Data Source=:memory:" : $"Data Source={path};Pooling=False");
        try
        {
            _conn.Open();
            Exec("PRAGMA foreign_keys=ON");
            Exec("PRAGMA busy_timeout=5000");
            if (!inMemory)
            {
                var check = Scalar("PRAGMA quick_check") as string;
                if (!string.Equals(check, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new StoreException(StoreError.Corrupt, "Database integrity check failed: " + check);
                Exec("PRAGMA journal_mode=WAL");
                Exec("PRAGMA synchronous=NORMAL");
            }
            Migrate(inMemory, o);
        }
        catch { _conn.Dispose(); throw; }

        Assets = new AssetRepo(this);
        Publishers = new PublisherRepo(this);
        Platforms = new PlatformRepo(this);
        Categories = new CategoryRepo(this);
        Apps = new AppRepo(this);
        Folders = new FolderRepo(this);
        Shortcuts = new ShortcutRepo(this);
        UserRules = new UserRuleRepo(this);
        FolderBindings = new FolderBindingRepo(this);
        Settings = new SettingsRepo(this, o.Clock ?? (() => DateTimeOffset.UtcNow));
    }

    // ---------- migrations ----------
    private void Migrate(bool inMemory, SqliteStoreOptions o)
    {
        var migrations = (o.Migrations ?? SchemaMigrations.All).OrderBy(m => m.Version).ToList();
        var latest = migrations.Max(m => m.Version);
        var current = Convert.ToInt32(Scalar("PRAGMA user_version"));

        if (current > latest)
            throw new StoreException(StoreError.DatabaseNewerThanApp,
                $"The database is version {current} but this app only understands up to {latest}. Update the app.");

        if (current < latest && current > 0 && !inMemory && o.BackupDirectory != null)
            BackupBeforeMigration(current, o);

        foreach (var m in migrations.Where(m => m.Version > current))
            InTransaction(() => { Exec(m.Sql); Exec($"PRAGMA user_version={m.Version}"); });

        SchemaVersion = latest;
    }

    private void BackupBeforeMigration(int fromVersion, SqliteStoreOptions o)
    {
        Directory.CreateDirectory(o.BackupDirectory!);
        var stamp = (o.Clock?.Invoke() ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var file = Path.Combine(o.BackupDirectory!, $"veyraui-v{fromVersion}-{stamp}.db");
        Exec($"VACUUM INTO '{file.Replace("'", "''")}'");   // consistent copy even while in WAL mode
        foreach (var old in new DirectoryInfo(o.BackupDirectory!).GetFiles("veyraui-v*.db").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name).Skip(Math.Max(o.KeepBackups, 1)))
            old.Delete();
    }

    /// <summary>One consistent copy per day, so a damaged database can be brought back. Keeps the newest ones.</summary>
    public void BackupDaily(string directory, DateTimeOffset now, int keep = 7)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"veyraui-daily-{now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.db");
        if (!File.Exists(file)) Exec($"VACUUM INTO '{file.Replace("'", "''")}'");
        foreach (var old in new DirectoryInfo(directory).GetFiles("veyraui-daily-*.db").OrderByDescending(f => f.Name).Skip(Math.Max(keep, 1)))
            old.Delete();
    }

    // ---------- plumbing ----------
    internal static StoreException Map(SqliteException e)
    {
        var m = e.Message;
        if (m.Contains("UNIQUE constraint failed") || m.Contains("PRIMARY KEY constraint failed")) return new(StoreError.UniqueViolation, m, e);
        if (m.Contains("FOREIGN KEY constraint failed")) return new(StoreError.ForeignKeyViolation, m, e);
        if (m.Contains("not a database") || m.Contains("malformed") || m.Contains("disk image")) return new(StoreError.Corrupt, m, e);
        return new(StoreError.Other, m, e);
    }

    private SqliteCommand Cmd(string sql, (string Name, object? Value)[] ps)
    {
        var c = _conn.CreateCommand();
        c.CommandText = sql;
        c.Transaction = _tx;
        foreach (var (n, v) in ps) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    internal int Exec(string sql, params (string, object?)[] ps)
    {
        lock (Gate)
        {
            try { using var c = Cmd(sql, ps); return c.ExecuteNonQuery(); }
            catch (SqliteException e) { throw Map(e); }
        }
    }

    internal object? Scalar(string sql, params (string, object?)[] ps)
    {
        lock (Gate)
        {
            try
            {
                using var c = Cmd(sql, ps);
                var v = c.ExecuteScalar();
                return v is DBNull ? null : v;
            }
            catch (SqliteException e) { throw Map(e); }
        }
    }

    internal List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] ps)
    {
        lock (Gate)
        {
            try
            {
                using var c = Cmd(sql, ps);
                using var r = c.ExecuteReader();
                var list = new List<T>();
                while (r.Read()) list.Add(read(r));
                return list;
            }
            catch (SqliteException e) { throw Map(e); }
        }
    }

    public void InTransaction(Action work)
    {
        lock (Gate)
        {
            if (_tx != null) { work(); return; }   // nested: join the outer transaction
            SqliteTransaction tx;
            try { tx = _conn.BeginTransaction(); }
            catch (SqliteException e) { throw Map(e); }
            _tx = tx;
            try
            {
                work();
                try { tx.Commit(); } catch (SqliteException e) { throw Map(e); }
            }
            catch
            {
                try { tx.Rollback(); } catch (Exception) { /* already finished */ }
                throw;
            }
            finally { _tx = null; tx.Dispose(); }
        }
    }

    public void Dispose() => _conn.Dispose();

    // ---------- generic table ----------
    internal abstract class Table<T>(SqliteStore db, string name, params string[] cols) : IRepository<T>
    {
        protected SqliteStore Db { get; } = db;
        private readonly string _select = $"SELECT Id,{string.Join(",", cols)} FROM {name}";

        protected abstract object?[] Values(T item);
        protected abstract T Read(SqliteDataReader r);
        protected abstract T WithId(T item, long id);
        protected abstract long IdOf(T item);
        protected virtual string OrderBy => "Id";

        private static (string, object?)[] P(object?[] v) => v.Select((x, i) => ($"@p{i}", x)).ToArray();

        public T Add(T item)
        {
            lock (Db.Gate)
            {
                var ps = string.Join(",", cols.Select((_, i) => $"@p{i}"));
                Db.Exec($"INSERT INTO {name}({string.Join(",", cols)}) VALUES({ps})", P(Values(item)));
                return WithId(item, Convert.ToInt64(Db.Scalar("SELECT last_insert_rowid()")));
            }
        }

        public T? Get(long id) => Db.Query(_select + " WHERE Id=@id", Read, ("@id", id)).FirstOrDefault();
        public IReadOnlyList<T> List() => Db.Query($"{_select} ORDER BY {OrderBy}", Read);

        public void Update(T item)
        {
            var set = string.Join(",", cols.Select((c, i) => $"{c}=@p{i}"));
            var ps = P(Values(item)).Append(("@id", (object?)IdOf(item))).ToArray();
            if (Db.Exec($"UPDATE {name} SET {set} WHERE Id=@id", ps) == 0)
                throw new StoreException(StoreError.NotFound, $"{name} {IdOf(item)} not found.");
        }

        public void Delete(long id)
        {
            if (Db.Exec($"DELETE FROM {name} WHERE Id=@id", ("@id", id)) == 0)
                throw new StoreException(StoreError.NotFound, $"{name} {id} not found.");
        }

        protected T? One(string where, params (string, object?)[] ps) => Db.Query($"{_select} WHERE {where}", Read, ps).FirstOrDefault();
        protected IReadOnlyList<T> Many(string where, params (string, object?)[] ps) => Db.Query($"{_select} WHERE {where} ORDER BY {OrderBy}", Read, ps);
    }

    internal static string D(DateTimeOffset d) => d.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
    internal static DateTimeOffset ParseD(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    // ---------- repositories ----------
    private sealed class AssetRepo(SqliteStore db) : Table<Asset>(db, "Asset", "Kind", "FileName", "Sha256", "CreatedUtc")
    {
        protected override object?[] Values(Asset a) => [a.Kind, a.FileName, a.Sha256, D(a.CreatedUtc)];
        protected override Asset Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), ParseD(r.GetString(4)));
        protected override Asset WithId(Asset a, long id) => a with { Id = id };
        protected override long IdOf(Asset a) => a.Id;
    }

    private sealed class PublisherRepo(SqliteStore db) : Table<Publisher>(db, "Publisher", "Name", "NameKey", "Source", "IconAssetId", "CreatedUtc"), INamedRepository<Publisher>
    {
        protected override object?[] Values(Publisher p) => [p.Name, Names.Key(p.Name), p.Source, p.IconAssetId, D(p.CreatedUtc)];
        protected override Publisher Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(3), NLong(r, 4), ParseD(r.GetString(5)));
        protected override Publisher WithId(Publisher p, long id) => p with { Id = id };
        protected override long IdOf(Publisher p) => p.Id;
        public Publisher? FindByName(string name) => One("NameKey=@k", ("@k", Names.Key(name)));
    }

    private sealed class PlatformRepo(SqliteStore db) : Table<Platform>(db, "Platform", "Name", "NameKey", "PublisherId", "Source", "IconAssetId", "CreatedUtc"), INamedRepository<Platform>
    {
        protected override object?[] Values(Platform p) => [p.Name, Names.Key(p.Name), p.PublisherId, p.Source, p.IconAssetId, D(p.CreatedUtc)];
        protected override Platform Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), NLong(r, 3), r.GetString(4), NLong(r, 5), ParseD(r.GetString(6)));
        protected override Platform WithId(Platform p, long id) => p with { Id = id };
        protected override long IdOf(Platform p) => p.Id;
        public Platform? FindByName(string name) => One("NameKey=@k", ("@k", Names.Key(name)));
    }

    private sealed class CategoryRepo(SqliteStore db) : Table<Category>(db, "Category", "Name", "NameKey", "Source", "IconAssetId", "CreatedUtc"), INamedRepository<Category>
    {
        protected override object?[] Values(Category c) => [c.Name, Names.Key(c.Name), c.Source, c.IconAssetId, D(c.CreatedUtc)];
        protected override Category Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(3), NLong(r, 4), ParseD(r.GetString(5)));
        protected override Category WithId(Category c, long id) => c with { Id = id };
        protected override long IdOf(Category c) => c.Id;
        public Category? FindByName(string name) => One("NameKey=@k", ("@k", Names.Key(name)));
    }

    private sealed class AppRepo(SqliteStore db) : Table<AppEntry>(db, "App", "Name", "NameKey", "PublisherId", "PlatformId", "CategoryId", "Source", "IconAssetId", "CreatedUtc"), IAppRepository
    {
        protected override object?[] Values(AppEntry a) => [a.Name, Names.Key(a.Name), a.PublisherId, a.PlatformId, a.CategoryId, a.Source, a.IconAssetId, D(a.CreatedUtc)];
        protected override AppEntry Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), NLong(r, 3), NLong(r, 4), NLong(r, 5), r.GetString(6), NLong(r, 7), ParseD(r.GetString(8)));
        protected override AppEntry WithId(AppEntry a, long id) => a with { Id = id };
        protected override long IdOf(AppEntry a) => a.Id;
        public IReadOnlyList<AppEntry> FindByName(string name) => Many("NameKey=@k", ("@k", Names.Key(name)));
    }

    private sealed class FolderRepo(SqliteStore db) : Table<FolderNode>(db, "Folder", "ParentId", "Name", "NameKey", "SortOrder", "IconAssetId", "CreatedUtc"), IFolderRepository
    {
        protected override object?[] Values(FolderNode f) => [f.ParentId, f.Name, Names.Key(f.Name), f.SortOrder, f.IconAssetId, D(f.CreatedUtc)];
        protected override FolderNode Read(SqliteDataReader r) => new(r.GetInt64(0), NLong(r, 1), r.GetString(2), r.GetInt32(4), NLong(r, 5), ParseD(r.GetString(6)));
        protected override FolderNode WithId(FolderNode f, long id) => f with { Id = id };
        protected override long IdOf(FolderNode f) => f.Id;
        protected override string OrderBy => "SortOrder, Id";
        public IReadOnlyList<FolderNode> Children(long? parentId) => Many("ParentId IS @p", ("@p", parentId));
    }

    private sealed class ShortcutRepo(SqliteStore db) : Table<ShortcutRecord>(db, "Shortcut",
        "PathKey", "Path", "FileName", "Kind", "Location", "IsShared", "Fingerprint", "Target", "Arguments", "WorkingDir",
        "IconPath", "IconIndex", "Url", "AppId", "FolderId", "Status", "FirstSeenUtc", "LastSeenUtc"), IShortcutRepository
    {
        protected override object?[] Values(ShortcutRecord s) =>
        [
            s.PathKey, s.Path, s.FileName, s.Kind.ToString(), s.Location, s.IsShared ? 1 : 0, s.Fingerprint, s.Target, s.Arguments, s.WorkingDir,
            s.IconPath, s.IconIndex, s.Url, s.AppId, s.FolderId, s.Status.ToString(), D(s.FirstSeenUtc), D(s.LastSeenUtc),
        ];

        protected override ShortcutRecord Read(SqliteDataReader r) => new(
            r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), Enum.Parse<ShortcutKind>(r.GetString(4)), r.GetString(5), r.GetInt64(6) != 0,
            r.GetString(7), NStr(r, 8), NStr(r, 9), NStr(r, 10), NStr(r, 11), r.GetInt32(12), NStr(r, 13),
            NLong(r, 14), NLong(r, 15), Enum.Parse<ShortcutStatus>(r.GetString(16)), ParseD(r.GetString(17)), ParseD(r.GetString(18)));

        protected override ShortcutRecord WithId(ShortcutRecord s, long id) => s with { Id = id };
        protected override long IdOf(ShortcutRecord s) => s.Id;
        public ShortcutRecord? FindByPathKey(string pathKey) => One("PathKey=@k", ("@k", pathKey));
        public IReadOnlyList<ShortcutRecord> ByFolder(long folderId) => Many("FolderId=@f", ("@f", folderId));
        public IReadOnlyList<ShortcutRecord> ByFingerprint(string fingerprint) => Many("Fingerprint=@f", ("@f", fingerprint));
    }

    private sealed class UserRuleRepo(SqliteStore db) : Table<UserRule>(db, "UserRule", "Name", "ConditionsJson", "PublisherId", "PlatformId", "CategoryId", "AppId", "FolderId", "Kind", "CreatedUtc"), IUserRuleRepository
    {
        protected override object?[] Values(UserRule r) => [r.Name, r.ConditionsJson, r.PublisherId, r.PlatformId, r.CategoryId, r.AppId, r.FolderId, r.Kind, D(r.CreatedUtc)];
        protected override UserRule Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), NLong(r, 3), NLong(r, 4), NLong(r, 5), NLong(r, 6), NLong(r, 7), NStr(r, 8), ParseD(r.GetString(9)));
        protected override UserRule WithId(UserRule r, long id) => r with { Id = id };
        protected override long IdOf(UserRule r) => r.Id;
    }

    private sealed class FolderBindingRepo(SqliteStore db) : Table<FolderBinding>(db, "FolderBinding", "EntityKind", "EntityKey", "FolderId", "CreatedUtc"), IFolderBindingRepository
    {
        protected override object?[] Values(FolderBinding b) => [b.EntityKind, b.EntityKey, b.FolderId, D(b.CreatedUtc)];
        protected override FolderBinding Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), ParseD(r.GetString(4)));
        protected override FolderBinding WithId(FolderBinding b, long id) => b with { Id = id };
        protected override long IdOf(FolderBinding b) => b.Id;
        public FolderBinding? FindByEntity(string entityKind, string entityKey) => One("EntityKind=@k AND EntityKey=@e", ("@k", entityKind), ("@e", entityKey));
        public IReadOnlyList<FolderBinding> ByFolder(long folderId) => Many("FolderId=@f", ("@f", folderId));
    }

    private sealed class SettingsRepo(SqliteStore db, Func<DateTimeOffset> clock) : ISettingsRepository
    {
        public string? Get(string key) => db.Scalar("SELECT SettingValue FROM Setting WHERE SettingKey=@k", ("@k", key)) as string;

        public void Set(string key, string value) => db.Exec(
            "INSERT INTO Setting(SettingKey, SettingValue, UpdatedUtc) VALUES(@k,@v,@u) " +
            "ON CONFLICT(SettingKey) DO UPDATE SET SettingValue=excluded.SettingValue, UpdatedUtc=excluded.UpdatedUtc",
            ("@k", key), ("@v", value), ("@u", D(clock())));

        public void Delete(string key) => db.Exec("DELETE FROM Setting WHERE SettingKey=@k", ("@k", key));
    }

    private static long? NLong(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
    private static string? NStr(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
