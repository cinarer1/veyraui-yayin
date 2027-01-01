namespace VeyraUI.Core;

/// <summary>Windows-style path normalisation used for comparisons only (never for file I/O).</summary>
public static class PathUtil
{
    public static string Normalize(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return "";
        var s = p.Trim().Trim('"');
        s = Environment.ExpandEnvironmentVariables(s);
        s = s.Replace('/', '\\');
        while (s.Length > 3 && s.EndsWith('\\')) s = s[..^1];
        return s;
    }

    private static readonly System.Text.RegularExpressions.Regex Ws = new(@"\s+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Collapses whitespace and lower-cases command-line arguments for comparison.</summary>
    public static string NormalizeArgs(string? a) => Ws.Replace((a ?? "").Trim(), " ").ToLowerInvariant();

    /// <summary>File name of a Windows-style path, independent of the OS the code runs on.</summary>
    public static string FileName(string? p)
    {
        var s = (p ?? "").Trim().Trim('"');
        var i = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
        return i >= 0 ? s[(i + 1)..] : s;
    }

    public static string Key(string? p) => Normalize(p).ToLowerInvariant();

    public static bool IsUnder(string? path, string? dir)
    {
        var p = Key(path);
        var d = Key(dir);
        if (p.Length == 0 || d.Length == 0) return false;
        var dWithSep = d.EndsWith('\\') ? d : d + "\\";
        return p.StartsWith(dWithSep, StringComparison.Ordinal) || p == d.TrimEnd('\\');
    }
}
