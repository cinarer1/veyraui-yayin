using System.Reflection;
using System.Text;
using VeyraUI.Core.Recognition;

namespace VeyraUI.Core.RemoteRules;

public enum PackRejection { NotConfigured, BadSignature, Invalid, NotNewer, NeedsNewerApp }

public sealed class PackRejectedException(PackRejection reason, string message) : Exception(message)
{
    public PackRejection Reason { get; } = reason;
}

/// <summary>A verified pack that may be installed, with what it would change.</summary>
public sealed record PackOffer(long Version, byte[] Envelope, int NewApps, int ChangedApps, int Platforms, int Publishers);

/// <summary>
/// The public key and addresses compiled into this build. Packs/update.url holds the GitHub repository that publishes
/// releases; the recognition list is the file rules.signed.json on its main branch. All files may be absent.
/// </summary>
public sealed record RulesChannel(string? PublicKeyPem, string? Url)
{
    public bool Configured => !string.IsNullOrWhiteSpace(PublicKeyPem) && !string.IsNullOrWhiteSpace(Url);

    public static RulesChannel BuiltIn()
        => new(Read("VeyraUI.Core.Packs.rules.pub"), RulesFileIn(UpdateAddress));

#if STORE_MSIX
    public static string? UpdateAddress => null;
#else
    public static string? UpdateAddress => Under(Read("VeyraUI.Core.Packs.update.url"), "")?.TrimEnd('/');
#endif

    /// <summary>The raw address of rules.signed.json for a https://github.com/owner/repo address.</summary>
    public static string? RulesFileIn(string? repository)
        => repository?.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) == true
            ? "https://raw.githubusercontent.com/" + repository["https://github.com/".Length..].TrimEnd('/') + "/main/rules.signed.json" : null;
    public static string? ReportAddress => Read("VeyraUI.Core.Packs.report.url") is { } u && u.StartsWith("https://script.google.com/", StringComparison.Ordinal) ? u : null;

    /// <summary>Joins the site address and a path; only https addresses count.</summary>
    public static string? Under(string? site, string path)
        => site?.Trim() is { } s && s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? s.TrimEnd('/') + "/" + path : null;

    private static string? Read(string name)
    {
        using var s = typeof(RulesChannel).Assembly.GetManifestResourceStream(name);
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd().Trim();
    }
}

/// <summary>
/// Keeps the downloaded rule pack and layers it over the built-in one. The signature is checked every time
/// the file is read, so a changed file is ignored. Rules only affect recognition; nothing is moved by them.
/// </summary>
public sealed class RemotePackStore(string directory, string? publicKeyPem, RulePack builtin, Version? appVersion = null)
{
    private readonly string _file = Path.Combine(directory, "rules.signed.json");
    private readonly Version _app = appVersion ?? typeof(RemotePackStore).Assembly.GetName().Version ?? new Version(0, 0);

    /// <summary>Version of the installed download, or 0.</summary>
    public long InstalledVersion => Load()?.Version ?? 0;

    public RulePack Effective => Load() is { } l ? RulePackLoader.Merge(builtin, l.Layer) : builtin;

    /// <summary>Checks a downloaded file. Changes nothing.</summary>
    public PackOffer Preview(byte[] envelope)
    {
        var (version, layer) = Open(envelope);
        var current = Load();
        if (version <= (current?.Version ?? 0)) throw new PackRejectedException(PackRejection.NotNewer, "Not newer than the installed pack.");
        var before = current == null ? builtin : RulePackLoader.Merge(builtin, current.Value.Layer);
        var known = before.Apps.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new PackOffer(version, envelope, layer.Apps.Count(a => !known.Contains(a.Id)), layer.Apps.Count(a => known.Contains(a.Id)),
            layer.Platforms.Count, layer.Publishers.Count);
    }

    public void Install(PackOffer offer)
    {
        _ = Preview(offer.Envelope);   // the offer may be stale by now
        Directory.CreateDirectory(directory);
        var temp = _file + ".tmp";
        File.WriteAllBytes(temp, offer.Envelope);
        File.Move(temp, _file, overwrite: true);
    }

    public void Remove() => File.Delete(_file);

    private (long Version, RulePack Layer)? Load()
    {
        try
        {
            if (!File.Exists(_file) || new FileInfo(_file).Length > SignedPack.MaxBytes) return null;
            return Open(File.ReadAllBytes(_file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PackRejectedException) { return null; }
    }

    private (long Version, RulePack Layer) Open(byte[] envelope)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem)) throw new PackRejectedException(PackRejection.NotConfigured, "This build has no public key.");
        var payload = SignedPack.Verify(envelope, publicKeyPem) ?? throw new PackRejectedException(PackRejection.BadSignature, "The signature is not valid.");
        RulePack layer;
        try { layer = RulePackLoader.Parse(Encoding.UTF8.GetString(payload)); }
        catch (PackException e) { throw new PackRejectedException(PackRejection.Invalid, e.Message); }

        if (!long.TryParse(layer.Version, out var version) || version <= 0 || layer.Publishers == null || layer.Platforms == null || layer.Apps == null || layer.Categories == null)
            throw new PackRejectedException(PackRejection.Invalid, "The version must be a positive whole number.");
        if (layer.MinAppVersion != null && (!Version.TryParse(layer.MinAppVersion, out var min) || min > _app))
            throw new PackRejectedException(PackRejection.NeedsNewerApp, "This pack needs a newer VeyraUI.");
        static bool Repeats(IEnumerable<string> ids) { var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); return ids.Any(i => !seen.Add(i)); }
        if (Repeats(layer.Publishers.Select(x => x.Id)) || Repeats(layer.Platforms.Select(x => x.Id)) || Repeats(layer.Categories.Select(x => x.Id)) || Repeats(layer.Apps.Select(x => x.Id)))
            throw new PackRejectedException(PackRejection.Invalid, "Duplicate ids.");
        // a layer may point at built-in publishers and categories, so the combined result is what gets validated
        var errors = RulePackLoader.Validate(RulePackLoader.Merge(builtin, layer));
        if (errors.Count > 0) throw new PackRejectedException(PackRejection.Invalid, string.Join(" | ", errors.Take(5)));
        return (version, layer);
    }
}
