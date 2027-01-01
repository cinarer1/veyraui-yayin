namespace VeyraUI.Core;

/// <summary>Layout of the per-user data folder (kept separate from the installed program files).</summary>
public sealed record VeyraUIPaths(string Root)
{
    public string Database => Path.Combine(Root, "veyraui.db");
    public string DatabaseBackups => Path.Combine(Root, "Backups", "Database");
    public string ShortcutBackups => Path.Combine(Root, "Backups", "Shortcuts");
    public string Journal => Path.Combine(Root, "Journal");
    public string Assets => Path.Combine(Root, "Assets");
    public string Logs => Path.Combine(Root, "Logs");

    public static VeyraUIPaths ForLocalAppData()
        => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeyraUI", "Data"));

    public VeyraUIPaths EnsureCreated()
    {
        foreach (var d in new[] { Root, DatabaseBackups, ShortcutBackups, Journal, Assets, Logs }) Directory.CreateDirectory(d);
        return this;
    }
}
