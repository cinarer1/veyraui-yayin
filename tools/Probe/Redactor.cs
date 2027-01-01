using System.Text.Encodings.Web;
using System.Text.Json;

namespace VeyraUI.Probe;

/// <summary>Removes the user name / profile path from text so a report can be shared safely.</summary>
public sealed class Redactor
{
    private readonly bool _enabled;
    private readonly string _profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly string _user = Environment.UserName;

    public Redactor(bool enabled) => _enabled = enabled;

    public string Apply(string s)
    {
        if (!_enabled || string.IsNullOrEmpty(s)) return s;
        s = s.Replace(_profile.Replace("\\", "\\\\"), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase); // JSON-escaped form
        s = s.Replace(_profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        if (_user.Length >= 3) s = s.Replace(_user, "<user>", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        // Keep non-ASCII characters (e.g. Turkish) literal; the default encoder writes \u00C7 which would defeat redaction.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serializes, redacts, and verifies nothing identifying is left; throws if it is.</summary>
    public string SerializeAndRedact<T>(T value)
    {
        var text = Apply(JsonSerializer.Serialize(value, JsonOpts));
        if (_enabled)
        {
            var leaked = _user.Length >= 3 && text.Contains(_user, StringComparison.OrdinalIgnoreCase);
            if (leaked) throw new InvalidOperationException("Maskeleme başarısız oldu; güvenlik için rapor yazılmadı.");
        }
        return text;
    }
}
