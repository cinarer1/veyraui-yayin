using System.Text.Encodings.Web;
using System.Text.Json;

namespace VeyraUI.Core.Privacy;

/// <summary>Removes the user name / profile path from text so a report can be shared safely.</summary>
public sealed class Redactor(bool enabled, string profilePath, string userName)
{
    public static Redactor ForCurrentUser(bool enabled = true)
        => new(enabled, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        // Keep non-ASCII characters literal; the default encoder writes \u00C7 which would defeat redaction.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The profile path is first swapped for a sentinel with no letters, so that replacing the user name afterwards
    // can never damage the "%USERPROFILE%" placeholder (a user called "user" or "profile" would otherwise corrupt it).
    private const string Sentinel = "\u0001";

    public string Apply(string s)
    {
        if (!enabled || string.IsNullOrEmpty(s)) return s;
        if (profilePath.Length > 0)
        {
            s = s.Replace(profilePath.Replace("\\", "\\\\"), Sentinel, StringComparison.OrdinalIgnoreCase); // JSON-escaped form
            s = s.Replace(profilePath, Sentinel, StringComparison.OrdinalIgnoreCase);
        }
        if (userName.Length >= 3) s = s.Replace(userName, "<user>", StringComparison.OrdinalIgnoreCase);
        return s.Replace(Sentinel, "%USERPROFILE%");
    }

    /// <summary>Serializes, redacts, and verifies nothing identifying is left; throws if it is.</summary>
    public string SerializeAndRedact<T>(T value)
    {
        var text = Apply(JsonSerializer.Serialize(value, JsonOpts));
        // Our own placeholders may contain the user name (a user called "user" → "<user>"); ignore them when checking for leaks.
        var probe = text.Replace("<user>", "").Replace("%USERPROFILE%", "");
        if (enabled && userName.Length >= 3 && probe.Contains(userName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Redaction failed; the report was not written for safety.");
        return text;
    }
}
