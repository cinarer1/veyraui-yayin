using System.Runtime.InteropServices;

namespace Microsoft.Data.Sqlite;

public class SqliteException : Exception
{
    public int SqliteErrorCode { get; }
    public SqliteException(string message, int code) : base(message) => SqliteErrorCode = code;
}

internal static class N
{
    const string Lib = "sqlite3";
    static N()
    {
        NativeLibrary.SetDllImportResolver(typeof(N).Assembly, (name, asm, path) =>
        {
            if (name != Lib) return IntPtr.Zero;
            foreach (var c in new[] { "libsqlite3.so.0", "libsqlite3.so", "winsqlite3.dll", "libsqlite3.dylib" })
                if (NativeLibrary.TryLoad(c, out var h)) return h;
            return IntPtr.Zero;
        });
    }
    public static void Touch() { }

    [DllImport(Lib)] public static extern int sqlite3_open_v2(IntPtr filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib)] public static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Lib)] public static extern int sqlite3_prepare_v2(IntPtr db, IntPtr sql, int n, out IntPtr stmt, out IntPtr tail);
    [DllImport(Lib)] public static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] public static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib)] public static extern int sqlite3_reset(IntPtr stmt);
    [DllImport(Lib)] public static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Lib)] public static extern int sqlite3_errcode(IntPtr db);
    [DllImport(Lib)] public static extern int sqlite3_total_changes(IntPtr db);
    [DllImport(Lib)] public static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Lib)] public static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Lib)] public static extern int sqlite3_column_type(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern long sqlite3_column_int64(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern double sqlite3_column_double(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern IntPtr sqlite3_column_text(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern IntPtr sqlite3_column_blob(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern int sqlite3_column_bytes(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern IntPtr sqlite3_column_name(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern int sqlite3_bind_parameter_index(IntPtr stmt, IntPtr name);
    [DllImport(Lib)] public static extern int sqlite3_bind_null(IntPtr stmt, int i);
    [DllImport(Lib)] public static extern int sqlite3_bind_int64(IntPtr stmt, int i, long v);
    [DllImport(Lib)] public static extern int sqlite3_bind_double(IntPtr stmt, int i, double v);
    [DllImport(Lib)] public static extern int sqlite3_bind_text(IntPtr stmt, int i, IntPtr s, int n, IntPtr destructor);
    [DllImport(Lib)] public static extern int sqlite3_bind_blob(IntPtr stmt, int i, byte[] b, int n, IntPtr destructor);

    public static readonly IntPtr Transient = new(-1);
    public static string Utf8(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p)!;
    public static void Check(IntPtr db, int rc)
    {
        if (rc is 0 or 100 or 101) return;
        throw new SqliteException($"SQLite Error {rc}: '{Utf8(sqlite3_errmsg(db))}'.", rc);
    }
}

public sealed class SqliteConnection : IDisposable
{
    private readonly string _cs;
    internal IntPtr Handle;
    internal SqliteTransaction? Tx;
    public SqliteConnection(string connectionString) { _cs = connectionString; N.Touch(); }

    public static void ClearAllPools() { }

    public void Open()
    {
        string? ds = null;
        foreach (var part in _cs.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('=');
            if (i > 0 && part[..i].Trim().Equals("Data Source", StringComparison.OrdinalIgnoreCase)) ds = part[(i + 1)..].Trim();
        }
        ds ??= ":memory:";
        var p = Marshal.StringToCoTaskMemUTF8(ds);
        try
        {
            var rc = N.sqlite3_open_v2(p, out Handle, 2 | 4, IntPtr.Zero); // READWRITE | CREATE
            if (rc != 0) throw new SqliteException($"SQLite Error {rc}: 'unable to open database'.", rc);
        }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    public SqliteCommand CreateCommand() => new(this);
    public SqliteTransaction BeginTransaction()
    {
        using (var c = CreateCommand()) { c.CommandText = "BEGIN DEFERRED"; c.ExecuteNonQuery(); }
        return Tx = new SqliteTransaction(this);
    }
    public void Close() { if (Handle != IntPtr.Zero) { N.sqlite3_close_v2(Handle); Handle = IntPtr.Zero; } }
    public void Dispose() => Close();
}

public sealed class SqliteTransaction : IDisposable
{
    private readonly SqliteConnection _c;
    private bool _done;
    internal SqliteTransaction(SqliteConnection c) => _c = c;
    private void End(string sql)
    {
        if (_done) throw new InvalidOperationException("Transaction already completed.");
        _done = true; _c.Tx = null;
        using var cmd = _c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    public void Commit() => End("COMMIT");
    public void Rollback() => End("ROLLBACK");
    public void Dispose() { if (!_done && _c.Handle != IntPtr.Zero) Rollback(); }
}

public sealed class SqliteParameterCollection
{
    internal readonly List<(string Name, object? Value)> Items = new();
    public void AddWithValue(string name, object? value) => Items.Add((name, value));
}

public sealed class SqliteCommand : IDisposable
{
    private readonly SqliteConnection _c;
    public string CommandText { get; set; } = "";
    public SqliteTransaction? Transaction { get; set; }
    public SqliteParameterCollection Parameters { get; } = new();
    internal SqliteCommand(SqliteConnection c) => _c = c;

    private void Bind(IntPtr stmt)
    {
        foreach (var (name, value) in Parameters.Items)
        {
            var np = Marshal.StringToCoTaskMemUTF8(name);
            int idx; try { idx = N.sqlite3_bind_parameter_index(stmt, np); } finally { Marshal.FreeCoTaskMem(np); }
            if (idx == 0) continue; // belongs to another statement of a multi-statement text
            int rc;
            switch (value)
            {
                case null or DBNull: rc = N.sqlite3_bind_null(stmt, idx); break;
                case bool b: rc = N.sqlite3_bind_int64(stmt, idx, b ? 1 : 0); break;
                case int or long or short or byte: rc = N.sqlite3_bind_int64(stmt, idx, Convert.ToInt64(value)); break;
                case double or float: rc = N.sqlite3_bind_double(stmt, idx, Convert.ToDouble(value)); break;
                case string s:
                    var sp = Marshal.StringToCoTaskMemUTF8(s);
                    try { rc = N.sqlite3_bind_text(stmt, idx, sp, -1, N.Transient); } finally { Marshal.FreeCoTaskMem(sp); }
                    break;
                case byte[] bytes: rc = N.sqlite3_bind_blob(stmt, idx, bytes, bytes.Length, N.Transient); break;
                default: throw new NotSupportedException("Unsupported parameter type " + value.GetType());
            }
            N.Check(_c.Handle, rc);
        }
    }

    private void Run(Func<IntPtr, bool> perStatement) // returns true to stop after this statement (reader keeps it open)
    {
        var sql = Marshal.StringToCoTaskMemUTF8(CommandText);
        try
        {
            var cur = sql;
            while (true)
            {
                N.Check(_c.Handle, N.sqlite3_prepare_v2(_c.Handle, cur, -1, out var stmt, out var tail));
                cur = tail;
                if (stmt != IntPtr.Zero)
                {
                    Bind(stmt);
                    if (perStatement(stmt)) return;
                }
                if (Marshal.ReadByte(cur) == 0) return;
            }
        }
        finally { Marshal.FreeCoTaskMem(sql); }
    }

    public int ExecuteNonQuery()
    {
        var before = N.sqlite3_total_changes(_c.Handle);
        Run(stmt =>
        {
            try { N.Check(_c.Handle, N.sqlite3_step(stmt)); }
            finally { N.sqlite3_finalize(stmt); }
            return false;
        });
        return N.sqlite3_total_changes(_c.Handle) - before;
    }

    public SqliteDataReader ExecuteReader()
    {
        SqliteDataReader? reader = null;
        Run(stmt => { reader = new SqliteDataReader(_c, stmt); return true; });
        return reader ?? throw new InvalidOperationException("No statement.");
    }

    public object? ExecuteScalar()
    {
        using var r = ExecuteReader();
        if (!r.Read()) return null;
        return r.GetValue(0);
    }

    public void Dispose() { }
}

public sealed class SqliteDataReader : IDisposable
{
    private readonly SqliteConnection _c;
    private IntPtr _stmt;
    internal SqliteDataReader(SqliteConnection c, IntPtr stmt) { _c = c; _stmt = stmt; }

    public int FieldCount => N.sqlite3_column_count(_stmt);

    public bool Read()
    {
        var rc = N.sqlite3_step(_stmt);
        if (rc == 100) return true;
        if (rc == 101) return false;
        N.Check(_c.Handle, rc);
        return false;
    }

    public int GetOrdinal(string name)
    {
        for (var i = 0; i < FieldCount; i++)
            if (string.Equals(N.Utf8(N.sqlite3_column_name(_stmt, i)), name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new ArgumentOutOfRangeException(nameof(name));
    }

    public bool IsDBNull(int i) => N.sqlite3_column_type(_stmt, i) == 5;
    public long GetInt64(int i) => N.sqlite3_column_int64(_stmt, i);
    public int GetInt32(int i) => (int)N.sqlite3_column_int64(_stmt, i);
    public bool GetBoolean(int i) => N.sqlite3_column_int64(_stmt, i) != 0;
    public double GetDouble(int i) => N.sqlite3_column_double(_stmt, i);
    public string GetString(int i) => N.Utf8(N.sqlite3_column_text(_stmt, i));

    public object GetValue(int i) => N.sqlite3_column_type(_stmt, i) switch
    {
        1 => N.sqlite3_column_int64(_stmt, i),
        2 => N.sqlite3_column_double(_stmt, i),
        3 => GetString(i),
        4 => CopyBlob(i),
        _ => DBNull.Value,
    };

    private byte[] CopyBlob(int i)
    {
        var n = N.sqlite3_column_bytes(_stmt, i);
        var b = new byte[n];
        if (n > 0) Marshal.Copy(N.sqlite3_column_blob(_stmt, i), b, 0, n);
        return b;
    }

    public void Dispose() { if (_stmt != IntPtr.Zero) { N.sqlite3_finalize(_stmt); _stmt = IntPtr.Zero; } }
}
