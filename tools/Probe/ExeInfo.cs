using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace VeyraUI.Probe;

public sealed record ExeMeta(string? Company, string? Product, string? Description, string? FileVersion, string? Signer);

public static class ExeInfo
{
    public static ExeMeta? Read(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return new ExeMeta(Clean(v.CompanyName), Clean(v.ProductName), Clean(v.FileDescription), Clean(v.FileVersion), Signer(path));
        }
        catch { return null; }
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>
    /// Phase 0: only reads the embedded Authenticode signer name. This does NOT prove the signature is valid
    /// (that needs WinVerifyTrust, planned for Phase 2).
    /// </summary>
    private static string? Signer(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // no non-obsolete API reads the signer from a signed PE; replaced by WinVerifyTrust in Phase 2
            var cert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            var m = Regex.Match(cert.Subject, "CN=(\"(?:[^\"]|\"\")*\"|[^,]+)");
            return m.Success ? m.Groups[1].Value.Trim('"') : cert.Subject;
        }
        catch { return null; }
    }
}
