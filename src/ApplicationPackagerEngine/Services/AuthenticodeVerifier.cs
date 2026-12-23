using System.Runtime.InteropServices;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Embedded Authenticode verification through WinVerifyTrust. A file signed
/// only through a system catalog carries no embedded signature and reports
/// NotSigned here.
/// </summary>
public static class AuthenticodeVerifier
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private const int TrustEExplicitDistrust = unchecked((int)0x800B0111);
    private const int CertEExpired = unchecked((int)0x800B0101);
    private const int CertEUntrustedRoot = unchecked((int)0x800B0109);
    private const int CertERevoked = unchecked((int)0x800B010C);
    private const int CryptERevoked = unchecked((int)0x80092010);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>Returns 0 when the Authenticode signature verifies, otherwise the WinVerifyTrust status.</summary>
    public static int Verify(string filePath) => Verify(filePath, checkRevocation: false);

    /// <summary>
    /// Like <see cref="Verify(string)"/>, and a signature that verifies gets a second pass that asks for revocation of the whole
    /// chain below the root. Only a certificate that the check reports as revoked changes the result. A revocation server that
    /// cannot be reached gives no answer, so the result of the first pass stands and an offline computer stages as before.
    /// </summary>
    public static int VerifyWithRevocation(string filePath)
    {
        var status = Verify(filePath, checkRevocation: false);
        if (status != 0) return status;
        var revocation = Verify(filePath, checkRevocation: true);
        return revocation is CertERevoked or CryptERevoked ? revocation : 0;
    }

    /// <summary>True for a status that shows a file changed after it was signed, or a signer that is distrusted or revoked.</summary>
    public static bool ShowsTampering(int status) => status is TrustEBadDigest or TrustEExplicitDistrust or CertERevoked or CryptERevoked;

    /// <summary>
    /// The rule for a download that the definition does not require to be signed. A signature that fails because the file changed
    /// after signing, or because the signer is distrusted or revoked, refuses the file. An unsigned file passes as before. A
    /// signature that does not chain to a trusted root on this computer, or has an expired certificate, passes with a warning,
    /// because that depends on this computer and shows no change of the file. Returns the status.
    /// </summary>
    public static int RefuseTamperedSignature(string filePath, Action<string>? onProgress = null)
    {
        var status = VerifyWithRevocation(filePath);
        var name = Path.GetFileName(filePath);
        if (status == 0)
        {
            onProgress?.Invoke($"Installer signature          : Valid ({name})");
            return 0;
        }
        if (ShowsTampering(status))
            throw new InvalidOperationException($"Installer signature is {StatusText(status)}, not Valid: {filePath}");
        if (status is TrustENoSignature or TrustESubjectFormUnknown or TrustEProviderUnknown) return status;
        onProgress?.Invoke($"WARNING: The signature of {name} is {StatusText(status)} (0x{status:X8}), not Valid. The file is staged as found.");
        return status;
    }

    private static int Verify(string filePath, bool checkRevocation)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(filePath),
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero
        };
        var pFile = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        var pGuid = Marshal.AllocCoTaskMem(Marshal.SizeOf<Guid>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            Marshal.StructureToPtr(GenericVerifyV2, pGuid, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = Marshal.SizeOf<WINTRUST_DATA>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData = IntPtr.Zero,
                dwUIChoice = 2,           // WTD_UI_NONE
                fdwRevocationChecks = checkRevocation ? 1 : 0,  // WTD_REVOKE_WHOLECHAIN or WTD_REVOKE_NONE
                dwUnionChoice = 1,        // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 0,
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                // The plain pass has no provider flags, as Get-AuthenticodeSignature passes: revocation follows the
                // machine's Software Publishing policy, so both give one verdict for one file.
                // The revocation pass asks for the chain without its root (WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT).
                dwProvFlags = checkRevocation ? 0x80 : 0,
                dwUIContext = 0,
                pSignatureSettings = IntPtr.Zero
            };
            return WinVerifyTrust(IntPtr.Zero, pGuid, ref data);
        }
        finally
        {
            Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            Marshal.FreeCoTaskMem(pFile);
            Marshal.FreeCoTaskMem(pGuid);
        }
    }

    /// <summary>
    /// Throws unless the file carries a valid Authenticode signature whose certificate names <paramref name="organization"/> as its
    /// organization.
    /// </summary>
    public static void RequireSigner(string filePath, string organization)
    {
        var name = Path.GetFileName(filePath);
        var status = VerifyWithRevocation(filePath);
        if (status != 0)
            throw new InvalidOperationException($"{name} signature status is {StatusText(status)} (0x{status:X8}), expected Valid; file discarded.");
        string subject = "";
        var named = false;
        try
        {
            // CreateFromSignedFile is the only API that extracts the signer certificate from an Authenticode-signed file;
            // X509CertificateLoader loads certificate blobs, not signatures.
#pragma warning disable SYSLIB0057
            using var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
            subject = cert.Subject;
            using var full = new System.Security.Cryptography.X509Certificates.X509Certificate2(cert);
            named = NamesOrganization(full.SubjectName, organization);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // A file whose certificate cannot be read names no organization.
        }
        if (!named)
            throw new InvalidOperationException($"{name} signer is '{subject}', expected the organization {organization}; file discarded.");
    }

    /// <summary>True when an organization attribute of the name is exactly <paramref name="organization"/>.</summary>
    public static bool NamesOrganization(System.Security.Cryptography.X509Certificates.X500DistinguishedName name, string organization)
    {
        const string organizationName = "2.5.4.10";
        return name.EnumerateRelativeDistinguishedNames().Any(part => !part.HasMultipleElements
            && part.GetSingleElementType().Value == organizationName
            && string.Equals(part.GetSingleElementValue(), organization, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Get-AuthenticodeSignature status name for a WinVerifyTrust result.</summary>
    public static string StatusText(int status) => status switch
    {
        0 => "Valid",
        TrustENoSignature => "NotSigned",
        TrustEBadDigest => "HashMismatch",
        TrustEExplicitDistrust or CertEUntrustedRoot or CertEExpired or CertERevoked or CryptERevoked => "NotTrusted",
        _ => $"UnknownError (0x{status:X8})"
    };

    /// <summary>Throws unless the installer carries a valid embedded signature whose certificates are not revoked.</summary>
    public static void RequireValid(string filePath, Action<string>? onProgress = null)
    {
        var status = VerifyWithRevocation(filePath);
        if (status != 0)
            throw new InvalidOperationException($"Installer signature is {StatusText(status)}, not Valid: {filePath}");
        onProgress?.Invoke($"Installer signature          : Valid ({Path.GetFileName(filePath)})");
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr hwnd, IntPtr pgActionID, ref WINTRUST_DATA pWVTData);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO
    {
        public int cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public int cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public int dwUIChoice;
        public int fdwRevocationChecks;
        public int dwUnionChoice;
        public IntPtr pFile;
        public int dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public int dwProvFlags;
        public int dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
