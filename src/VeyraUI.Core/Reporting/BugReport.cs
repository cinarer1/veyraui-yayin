using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using VeyraUI.Core.Privacy;

namespace VeyraUI.Core.Reporting;

/// <summary>The last errors of this run, for a bug report the user may choose to send.</summary>
public sealed class ErrorLog
{
    private readonly Queue<string> _entries = new();
    public void Add(Exception e)
    {
        lock (_entries)
        {
            _entries.Enqueue($"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} {e.GetType().Name}: {e.Message}\n{Cut(e.StackTrace ?? "", 1500)}");
            while (_entries.Count > 10) _entries.Dequeue();
        }
    }
    public IReadOnlyList<string> Entries { get { lock (_entries) return _entries.ToList(); } }
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed record ReportInput(string Description, string? Email, bool IncludeDiagnostics);

public sealed record ReportDiagnostics(string Language, IReadOnlyDictionary<string, string> Settings,
    IReadOnlyDictionary<string, int> Counts, IReadOnlyList<string> Errors);

/// <summary>
/// Builds the exact text that would be sent. Free text is cleaned of paths, shortcut names, e-mail addresses
/// and the user name; the only contact data is what the user typed into the e-mail box.
/// </summary>
public static partial class BugReport
{
    public const int MaxDescription = 4000, MaxBytes = 60_000;

    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\)[^\r\n""'<>|]*?(?=(?::line \d+)|[\r\n""'<>|]|$)")] private static partial Regex Paths();
    [GeneratedRegex(@"[^\\/:*?""<>|'\r\n]+\.(?:lnk|url)\b", RegexOptions.IgnoreCase)] private static partial Regex Shortcuts();
    [GeneratedRegex(@"[^\s@<>""']+@[^\s@<>""']+\.[^\s@<>""']+")] private static partial Regex Emails();

    public static string Clean(string text, Redactor redactor)
        => redactor.Apply(Emails().Replace(Shortcuts().Replace(Paths().Replace(text, "<path>"), "<shortcut>"), "<email>"));

    public static bool IsValidEmail(string? email)
        => string.IsNullOrWhiteSpace(email) || (email.Trim().Length <= 200 && Emails().Match(email.Trim()).Value == email.Trim());

    public static string Build(ReportInput input, ReportDiagnostics diagnostics, string appVersion, string os, Redactor redactor, Guid id, DateTimeOffset now)
    {
        var description = Clean(input.Description.Trim(), redactor);
        var report = new
        {
            format = LegacyCompatibility.ReportFormat, version = 1, id, createdUtc = now.UtcDateTime,
            appVersion, os,
            description = description.Length <= MaxDescription ? description : description[..MaxDescription],
            email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim(),
            diagnostics = input.IncludeDiagnostics
                ? diagnostics with { Errors = diagnostics.Errors.Select(e => Clean(e, redactor)).ToList() }
                : null,
        };
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var json = JsonSerializer.Serialize(report, options);
        // oldest errors go first if the report is too big
        while (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes && report.diagnostics is { Errors.Count: > 0 } d)
        {
            report = report with { diagnostics = d with { Errors = d.Errors.Skip(1).ToList() } };
            json = JsonSerializer.Serialize(report, options);
        }
        return json;
    }
}
