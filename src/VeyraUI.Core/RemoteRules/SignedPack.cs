using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VeyraUI.Core.RemoteRules;

/// <summary>ECDSA P-256 / SHA-256 envelope around a rule pack. The signature covers the exact payload bytes.</summary>
public static class SignedPack
{
    public const int MaxBytes = 2_000_000;
    private static readonly byte[] Context = Encoding.ASCII.GetBytes("veyraui-rulepack-v1\n");
    private static readonly byte[] PreviousContext = Encoding.ASCII.GetBytes(LegacyCompatibility.SignatureContext);

    private sealed record Envelope(string? Payload, string? Signature);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static byte[] Sign(byte[] payload, ECDsa privateKey)
    {
        // Keep newly published packs readable by previously installed clients.
        byte[] signed = [.. PreviousContext, .. payload];
        var signature = privateKey.SignData(signed, HashAlgorithmName.SHA256);
        return JsonSerializer.SerializeToUtf8Bytes(new Envelope(Convert.ToBase64String(payload), Convert.ToBase64String(signature)), Json);
    }

    /// <summary>Returns the payload only if the signature is valid for this public key; otherwise null.</summary>
    public static byte[]? Verify(byte[] envelope, string publicKeyPem)
    {
        if (envelope.Length > MaxBytes) return null;
        try
        {
            var e = JsonSerializer.Deserialize<Envelope>(envelope, Json);
            if (e?.Payload == null || e.Signature == null) return null;
            var payload = Convert.FromBase64String(e.Payload);
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            byte[] signed = [.. Context, .. payload];
            byte[] signature = Convert.FromBase64String(e.Signature);
            if (key.VerifyData(signed, signature, HashAlgorithmName.SHA256)) return payload;
            byte[] previous = [.. PreviousContext, .. payload];
            return key.VerifyData(previous, signature, HashAlgorithmName.SHA256) ? payload : null;
        }
        catch (Exception x) when (x is JsonException or FormatException or CryptographicException or ArgumentException) { return null; }
    }
}
