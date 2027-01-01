using System.Text.RegularExpressions;
using VeyraUI.Core.Launchers;

namespace VeyraUI.Core.Shortcuts;

public sealed record GameMatch(InstalledGame Game, string Evidence, double Confidence);

public static partial class GameMatcher
{
    [GeneratedRegex(@"/gameid[= ]""?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex GogGameId();

    /// <summary>
    /// Ties a shortcut to a game a launcher knows about. Evidence, strongest first: launch URL id, launcher arguments
    /// (GOG /gameId=), target inside the game's install folder, icon inside the game's install folder.
    /// </summary>
    public static GameMatch? Match(string? targetPath, string? url, IReadOnlyList<InstalledGame> games, string? arguments = null, string? iconPath = null)
    {
        var steamId = UrlFile.TryGetSteamAppId(url);
        if (steamId != null)
        {
            var g = games.FirstOrDefault(x => x.Platform == "Steam" && x.Id == steamId);
            if (g != null) return new GameMatch(g, $"steam URL app id {steamId} matches an installed appmanifest", 0.99);
        }

        var epicName = UrlFile.TryGetEpicAppName(url);
        if (epicName != null)
        {
            var g = games.FirstOrDefault(x => x.Platform == "Epic Games" && string.Equals(x.Id, epicName, StringComparison.OrdinalIgnoreCase));
            if (g != null) return new GameMatch(g, $"Epic URL app '{epicName}' matches an installed game record", 0.99);
        }

        if (!string.IsNullOrEmpty(arguments))
        {
            var m = GogGameId().Match(arguments);
            if (m.Success)
            {
                var g = games.FirstOrDefault(x => x.Platform == "GOG Galaxy" && x.Id == m.Groups[1].Value);
                if (g != null) return new GameMatch(g, $"GOG launch argument /gameId={m.Groups[1].Value} matches an installed game", 0.97);
            }
        }

        foreach (var (path, what, conf) in new[] { (targetPath, "target", 0.92), (iconPath, "icon", 0.85) })
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var best = games
                .Where(g => !string.IsNullOrEmpty(g.InstallDir) && PathUtil.IsUnder(path, g.InstallDir))
                .OrderByDescending(g => PathUtil.Key(g.InstallDir).Length)
                .FirstOrDefault();
            if (best != null) return new GameMatch(best, $"{what} is inside the {best.Platform} install folder of '{best.Name}'", conf);
        }
        return null;
    }
}
