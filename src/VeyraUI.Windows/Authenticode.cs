using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace VeyraUI.Windows;

/// <summary>
/// Signature checks for EXE files. <see cref="Verify"/> asks Windows (WinVerifyTrust, no network).
/// <see cref="SignerName"/> returns the common name of the actual code-signing (leaf) certificate.
/// </summary>
public static class Authenticode
{
    private const uint TRUST_E_NOSIGNATURE = 0x800B0100;
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; public IntPtr pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData;
        public uint dwUIChoice; public uint fdwRevocationChecks; public uint dwUnionChoice; public IntPtr pFile;
        public uint dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference;
        public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [In] ref Guid action, ref WINTRUST_DATA data);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptQueryObject(uint dwObjectType, string pvObject, uint dwExpectedContentTypeFlags, uint dwExpectedFormatTypeFlags,
        uint dwFlags, out uint pdwMsgAndCertEncodingType, out uint pdwContentType, out uint pdwFormatType,
        out IntPtr phCertStore, out IntPtr phMsg, IntPtr ppvContext);

    [DllImport("crypt32.dll")] private static extern bool CertCloseStore(IntPtr hCertStore, uint dwFlags);
    [DllImport("crypt32.dll")] private static extern bool CryptMsgClose(IntPtr hCryptMsg);

    /// <returns>true = valid embedded signature; false = signature present but not trusted/valid; null = no embedded signature (unsigned or catalog-signed).</returns>
    public static bool? Verify(string path)
    {
        var filePath = Marshal.StringToCoTaskMemUni(path);
        var fileInfoPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = filePath };
            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE (never touch the network)
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x10 | 0x1000, // WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = GenericVerifyV2;
            var rc = WinVerifyTrust(new IntPtr(-1), ref action, ref data);   // INVALID_HANDLE_VALUE: no UI parent
            if (rc == 0) return true;
            return rc == TRUST_E_NOSIGNATURE ? null : false;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException) { return null; }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
            Marshal.FreeCoTaskMem(filePath);
        }
    }

    /// <summary>Common name of the code-signing certificate, or null if the file has no embedded signature.</summary>
    public static string? SignerName(string path)
    {
        try
        {
            // CERT_QUERY_OBJECT_FILE=1, CONTENT_FLAG_PKCS7_SIGNED_EMBED=0x400, FORMAT_FLAG_BINARY=2
            if (!CryptQueryObject(1, path, 0x400, 2, 0, out _, out _, out _, out var hStore, out var hMsg, IntPtr.Zero)) return null;
            try
            {
                using var store = new X509Store(hStore);
                foreach (var cert in store.Certificates)
                {
                    var isCa = cert.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault()?.CertificateAuthority ?? false;
                    var codeSigning = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                        .Any(e => e.EnhancedKeyUsages.OfType<System.Security.Cryptography.Oid>().Any(o => o.Value == "1.3.6.1.5.5.7.3.3"));
                    if (!isCa && codeSigning) return CommonName(cert.Subject);
                }
                return null;
            }
            finally { CertCloseStore(hStore, 0); CryptMsgClose(hMsg); }
        }
        catch (Exception) { return null; }
    }

    private static string CommonName(string subject)
    {
        var m = Regex.Match(subject, "CN=(\"(?:[^\"]|\"\")*\"|[^,]+)");
        return m.Success ? m.Groups[1].Value.Trim('"') : subject;
    }
}
