using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.RemoteRules;

// Developer-only tool. The private key stays on the developer's PC and is never part of the repository.
//   keygen  <private-key.pem>                                   (run once, from the repository folder)
//   publish <csv-folder> <version> <private-key.pem> <out.json>
//   verify  <signed.json>
try
{
    var repo = FindRepository();
    var publicKeyFile = Path.Combine(repo, "src", "VeyraUI.Core", "Packs", "rules.pub");
    switch (args)
    {
        case ["keygen", var keyPath]:
        {
            var full = Path.GetFullPath(keyPath);
            if (full.StartsWith(repo + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return Fail("Gizli anahtar proje klasörünün DIŞINDA olmalı.");
            if (File.Exists(full) || File.Exists(publicKeyFile))
                return Fail("Anahtar zaten var. Üzerine yazılmaz: yeni anahtar, kurulu uygulamaların güncelleme almasını keser.");
            var password = Password("Yeni anahtar parolası (en az 8 karakter): ");
            if (password.Length < 8) return Fail("Parola en az 8 karakter olmalı.");
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(full, key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000)));
            File.WriteAllText(publicKeyFile, key.ExportSubjectPublicKeyInfoPem());
            Console.WriteLine($"Gizli anahtar: {full}\nYedeğini güvenli bir yerde sakla; kimseyle paylaşma.\nAçık anahtar: {publicKeyFile} (uygulamaya gömülür)");
            return 0;
        }
        case ["publish", var sheets, var versionText, var keyPath, var output]:
        {
            if (!long.TryParse(versionText, out var version) || version <= 0) return Fail("Sürüm pozitif bir tam sayı olmalı.");
            if (!File.Exists(publicKeyFile)) return Fail("Önce keygen çalıştır.");
            var pack = SheetImport.FromFolder(sheets, version);
            var payload = JsonSerializer.SerializeToUtf8Bytes(pack, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            using var key = ECDsa.Create();
            key.ImportFromEncryptedPem(File.ReadAllText(keyPath), Password("Anahtar parolası: "));
            var signed = SignedPack.Sign(payload, key);
            // the same checks the application will run
            var offer = Store(repo, File.ReadAllText(publicKeyFile)).Preview(signed);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllBytes(output, signed);
            Console.WriteLine($"Yazıldı: {output}\nSürüm {offer.Version}: {offer.NewApps} yeni, {offer.ChangedApps} değişen uygulama; {offer.Platforms} platform, {offer.Publishers} yayıncı.");
            return 0;
        }
        case ["verify", var file]:
        {
            if (!File.Exists(publicKeyFile)) return Fail("Açık anahtar yok.");
            var offer = Store(repo, File.ReadAllText(publicKeyFile)).Preview(File.ReadAllBytes(file));
            Console.WriteLine($"İmza geçerli. Sürüm {offer.Version}.");
            return 0;
        }
        default:
            return Fail("Kullanım: keygen <anahtar.pem> | publish <csv-klasörü> <sürüm> <anahtar.pem> <çıktı.json> | verify <dosya.json>");
    }
}
catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or CryptographicException or PackRejectedException or ArgumentException)
{
    return Fail(e.Message);
}

static int Fail(string message) { Console.Error.WriteLine("HATA: " + message); return 1; }

static RemotePackStore Store(string repo, string publicKey)
    => new(Path.Combine(Path.GetTempPath(), "veyraui-none-" + Guid.NewGuid().ToString("N")), publicKey, RulePackLoader.LoadBuiltin());

static string FindRepository()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
        if (Directory.Exists(Path.Combine(d.FullName, "src", "VeyraUI.Core"))) return d.FullName;
    throw new IOException("Aracı proje klasöründen çalıştır.");
}

static string Password(string prompt)
{
    if (Environment.GetEnvironmentVariable("VEYRAUI_KEY_PASSWORD") is { Length: > 0 } fromEnvironment) return fromEnvironment;
    Console.Write(prompt);
    var sb = new StringBuilder();
    while (Console.ReadKey(intercept: true) is var k && k.Key != ConsoleKey.Enter)
        if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
        else sb.Append(k.KeyChar);
    Console.WriteLine();
    return sb.ToString();
}
