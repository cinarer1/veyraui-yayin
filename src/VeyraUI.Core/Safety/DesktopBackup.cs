using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Safety;

public static class DesktopBackup
{
    /// <summary>Copies every tracked, present shortcut file (user desktop and managed folders; shared desktop files are readable, so they are included) into a snapshot.</summary>
    public static BackupManifest CreateFull(IStore store, BackupService backup, string label = "full desktop snapshot")
        => backup.Snapshot(store.Shortcuts.List().Where(s => s.Status == ShortcutStatus.Present).Select(s => s.Path), label);
}
