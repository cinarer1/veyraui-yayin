using System.IO;
using Velopack;

namespace VeyraUI.App.Updates;

/// <summary>
/// Used by update-test.cmd: a real check, download, install and restart from a local folder.
/// Works only inside the throw-away test package, never in a normal installation.
/// </summary>
public static class UpdateSelfTest
{
    public const string TestPackId = "VeyraUIUpdateTest";

    public static bool TryRun(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--update-selftest-done")
        {
            var after = new UpdateManager(Path.GetTempPath());
            if (after.AppId == TestPackId) File.AppendAllText(args[1], $"UPDATED {after.CurrentVersion}\r\n");
            return true;
        }
        if (args.Length < 3 || args[0] != "--update-selftest") return false;

        var feed = args[1];
        var report = args[2];
        try
        {
            var manager = new UpdateManager(feed);
            if (manager.AppId != TestPackId) return true;
            File.AppendAllText(report, $"INSTALLED {manager.CurrentVersion}\r\n");
            var found = manager.CheckForUpdates();
            if (found == null) { File.AppendAllText(report, "FAIL no update found\r\n"); return true; }
            File.AppendAllText(report, $"FOUND {found.TargetFullRelease.Version}\r\n");
            var steps = new List<int>();
            manager.DownloadUpdates(found, steps.Add);
            File.AppendAllText(report, $"DOWNLOADED progress: {string.Join(' ', steps)}\r\n");
            manager.WaitExitThenApplyUpdates(found.TargetFullRelease, silent: true, restart: true, ["--update-selftest-done", report]);
        }
        catch (Exception e) { File.AppendAllText(report, $"FAIL {e.GetType().Name}: {e.Message}\r\n"); }
        return true;
    }
}
