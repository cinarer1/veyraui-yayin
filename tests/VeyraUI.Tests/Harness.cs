using VeyraUI.Core;

namespace VeyraUI.Tests;

public static class T
{
    public static readonly List<(string Name, Action Body)> All = new();
    public static void Add(string name, Action body) => All.Add((name, body));

    public static void True(bool c, string msg = "assertion failed") { if (!c) throw new Exception(msg); }
    public static void Eq<TV>(TV expected, TV actual, string what = "")
    {
        if (!EqualityComparer<TV>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>");
    }

    public static void Throws<TEx>(Action a, Func<TEx, bool>? check = null) where TEx : Exception
    {
        try { a(); }
        catch (TEx e) { if (check != null && !check(e)) throw new Exception($"wrong exception detail: {e.Message}"); return; }
        throw new Exception($"expected {typeof(TEx).Name} but nothing was thrown");
    }

    public static void ThrowsVeyraUI(VeyraUIError code, Action a) => Throws<VeyraUIException>(a, e => e.Code == code);
    public static void ThrowsStore(StoreError kind, Action a) => Throws<StoreException>(a, e => e.Kind == kind);
}

public static class Tmp
{
    private static readonly List<string> Dirs = new();
    public static string Dir()
    {
        var d = Directory.CreateTempSubdirectory("veyraui-test-").FullName;
        lock (Dirs) Dirs.Add(d);
        return d;
    }
    public static void Cleanup() { foreach (var d in Dirs) try { VeyraUI.Core.Safety.SafeDelete.Tree(d); } catch { } }
}
