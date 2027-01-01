namespace VeyraUI.Core.Launchers;

/// <summary>A game as recorded by a launcher's own install records.</summary>
public sealed record InstalledGame(string Platform, string Id, string Name, string? InstallDir, string? Executable = null);

/// <summary>What a launcher integration found: is it installed, a short note, and the games it lists.</summary>
public sealed record LauncherReport(string Platform, bool Found, string? Detail, IReadOnlyList<InstalledGame> Games);

/// <summary>Asks the game launchers of this PC what is installed (Windows: registry + launcher files).</summary>
public interface ILauncherSource
{
    IReadOnlyList<LauncherReport> Discover(IReadOnlyList<Recognition.InstalledApp> installed);
}
