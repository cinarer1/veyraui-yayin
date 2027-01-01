using System.Text;

namespace VeyraUI.Core.Icons;

/// <summary>
/// Minimal desktop.ini editor. Reads any encoding Windows may have used, changes only the requested key and keeps every
/// other line (sections, keys, comments) exactly as the user/Windows left it. Writes UTF-16 LE with BOM, as Explorer does.
/// </summary>
public sealed class DesktopIni
{
    private readonly List<string> _lines;
    private DesktopIni(List<string> lines) => _lines = lines;

    public static DesktopIni Empty() => new([]);

    /// <param name="ansi">Encoding for legacy (non-Unicode) files. Default: the machine's ANSI code page (e.g. Windows-1254 for Turkish).</param>
    public static DesktopIni Parse(byte[] bytes, Encoding? ansi = null)
    {
        var text = Decode(bytes, ansi ?? DefaultAnsi()).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new DesktopIni(lines);
    }

    private static Encoding DefaultAnsi()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var cp = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            if (cp > 0) return Encoding.GetEncoding(cp);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { }
        return Encoding.Latin1;
    }

    private static string Decode(byte[] b, Encoding ansi)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        if (b.Length >= 4 && b[1] == 0 && b[3] == 0) return Encoding.Unicode.GetString(b);     // UTF-16 LE without BOM
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b); }           // valid UTF-8 without BOM (also plain ASCII)
        catch (DecoderFallbackException) { return ansi.GetString(b); }                            // legacy ANSI: decode with the real code page, never guess Latin-1 for Turkish text
    }

    private static bool IsSection(string line) { var t = line.Trim(); return t.Length > 2 && t[0] == '[' && t[^1] == ']'; }
    private static string SectionName(string line) => line.Trim()[1..^1].Trim();

    private (int Start, int End) FindSection(string section)
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            if (!IsSection(_lines[i]) || !SectionName(_lines[i]).Equals(section, StringComparison.OrdinalIgnoreCase)) continue;
            var end = i + 1;
            while (end < _lines.Count && !IsSection(_lines[end])) end++;
            return (i, end);
        }
        return (-1, -1);
    }

    private static bool IsKey(string line, string key)
    {
        var eq = line.IndexOf('=');
        return eq > 0 && !line.TrimStart().StartsWith(';') && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
    }

    public string? Get(string section, string key)
    {
        var (s, e) = FindSection(section);
        if (s < 0) return null;
        for (var i = s + 1; i < e; i++) if (IsKey(_lines[i], key)) return _lines[i][(_lines[i].IndexOf('=') + 1)..].Trim();
        return null;
    }

    public void Set(string section, string key, string value)
    {
        var (s, e) = FindSection(section);
        if (s < 0) { _lines.Add($"[{section}]"); _lines.Add($"{key}={value}"); return; }
        for (var i = s + 1; i < e; i++) if (IsKey(_lines[i], key)) { _lines[i] = $"{key}={value}"; return; }
        var last = e; while (last > s + 1 && _lines[last - 1].Trim().Length == 0) last--;
        _lines.Insert(last, $"{key}={value}");
    }

    public bool Remove(string section, string key)
    {
        var (s, e) = FindSection(section);
        if (s < 0) return false;
        for (var i = s + 1; i < e; i++) if (IsKey(_lines[i], key)) { _lines.RemoveAt(i); return true; }
        return false;
    }

    /// <summary>True if any real "key=value" line remains (comments and empty sections do not count).</summary>
    public bool HasKeys => _lines.Any(l => !IsSection(l) && l.Contains('=') && !l.TrimStart().StartsWith(';'));

    public byte[] ToBytes()
    {
        var text = string.Join("\r\n", _lines) + "\r\n";
        return [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)];
    }
}
