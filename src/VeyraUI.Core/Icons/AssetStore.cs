using System.Security.Cryptography;
using System.Text.RegularExpressions;
using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Icons;

/// <summary>Keeps the ORIGINAL logos (the app data folder is the source of truth; folder icons are generated from them and can always be rebuilt).</summary>
public sealed class AssetStore(string root, IStore store, Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);

    public Asset Add(byte[] data, string kind, string originalFileName)
    {
        var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var existing = store.Assets.List().FirstOrDefault(a => a.Sha256 == sha);
        var ext = Regex.Match(Path.GetExtension(originalFileName).ToLowerInvariant(), "^\\.[a-z0-9]{1,5}$").Success ? Path.GetExtension(originalFileName).ToLowerInvariant() : ".bin";
        var file = Path.Combine(root, sha + ext);
        Directory.CreateDirectory(root);
        if (!File.Exists(file)) File.WriteAllBytes(file, data);
        return existing ?? store.Assets.Add(new Asset(0, kind, sha + ext, sha, _now()));
    }

    public byte[] Read(Asset a)
    {
        var path = Path.Combine(root, Path.GetFileName(a.FileName));   // GetFileName: a database value can never escape the folder
        var bytes = File.ReadAllBytes(path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(a.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Stored logo is damaged: " + a.FileName);
        return bytes;
    }
}
