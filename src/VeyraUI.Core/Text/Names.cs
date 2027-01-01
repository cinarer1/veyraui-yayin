using System.Text;
using System.Text.RegularExpressions;

namespace VeyraUI.Core.Text;

public static partial class Names
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Ws();

    public static string Collapse(string? s) => Ws().Replace(s ?? "", " ").Trim();

    /// <summary>
    /// Case-insensitive identity of a name, matching how NTFS compares folder names
    /// (its upper-case table maps both 'i' and 'ı' to 'I', but keeps 'İ' distinct).
    /// Independent of the current culture and of ICU availability.
    /// </summary>
    public static string Key(string? name) => Collapse(name).Replace('ı', 'I').ToUpperInvariant();

    /// <summary>Case/Turkish-dot-insensitive form for comparing display text ("Riot İstemcisi" == "riot istemcisi").</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c is 'İ' or 'I' or 'ı' ? 'i' : char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>"OYUNLAR" → "Oyunlar" (only the first letter upper-case). Turkish rules: i→İ, I→ı.</summary>
    public static string SentenceCase(string? name, bool turkish)
    {
        var s = Collapse(name);
        if (s.Length == 0) return s;
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            sb.Append(i == 0 ? Upper(c, turkish) : Lower(c, turkish));
        }
        return sb.ToString();
    }

    private static char Upper(char c, bool tr) => tr switch
    {
        true when c == 'i' => 'İ',
        true when c == 'ı' => 'I',
        _ => char.ToUpperInvariant(c),
    };

    private static char Lower(char c, bool tr) => tr switch
    {
        true when c == 'I' => 'ı',
        true when c == 'İ' => 'i',
        _ => char.ToLowerInvariant(c),
    };
}
