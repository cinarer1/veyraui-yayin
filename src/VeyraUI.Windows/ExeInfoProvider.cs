using System.Collections.Concurrent;
using System.Diagnostics;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Windows;

/// <summary>Version-info + signature facts for an EXE. Results are cached per file for the lifetime of the object.</summary>
public sealed class ExeInfoProvider(bool verifySignatures = true) : IExeInfoProvider
{
    private readonly ConcurrentDictionary<string, ExeFacts?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ExeFacts? Read(string exePath) => _cache.GetOrAdd(exePath, Load);

    private ExeFacts? Load(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            static string? C(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            string? signer = null; bool? valid = null;
            if (verifySignatures) { signer = Authenticode.SignerName(path); valid = signer == null ? null : Authenticode.Verify(path); }
            return new ExeFacts(C(v.CompanyName), C(v.ProductName), C(v.FileDescription), signer, valid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileNotFoundException) { return null; }
    }
}
