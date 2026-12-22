using System.ComponentModel;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ApplicationPackagerEngine.Models.Signing;

namespace ApplicationPackagerEngine.Services.Signing;

/// <summary>
/// Signs scripts in place per category and verifies the result. The Sign and
/// Require switches of a category are independent: Sign alone is best effort
/// and records Failed without refusing, Require without Sign accepts only an
/// already-intact signature, and a TimestampRequired policy throws when no
/// timestamp results.
/// </summary>
public sealed class ScriptSigningService
{
    private readonly SigningCertificateService _certificates;
    private readonly Func<string, X509Certificate2, string, string?, uint> _signer;
    private readonly TimeSpan _timestampRetryDelay;

    /// <summary>The attempts to sign one file while the timestamp server does not answer: the first and two more.</summary>
    internal const int TimestampAttempts = 3;

    public ScriptSigningService(SigningCertificateService? certificates = null)
        : this(certificates, null, null)
    {
    }

    internal ScriptSigningService(SigningCertificateService? certificates,
        Func<string, X509Certificate2, string, string?, uint>? signer, TimeSpan? timestampRetryDelay)
    {
        _certificates = certificates ?? new SigningCertificateService();
        _signer = signer ?? SignFile;
        _timestampRetryDelay = timestampRetryDelay ?? TimeSpan.FromSeconds(2);
    }

    public SigningCertificateService Certificates => _certificates;

    /// <summary>
    /// Writes an Authenticode signature into the file through the operating
    /// system's signer. Returns the signer's error code, 0 when it reports
    /// success; the caller verifies the file to learn what was written.
    /// Throws ArgumentException for a malformed timestamp URL, an unknown hash
    /// algorithm or a certificate unfit for signing.
    /// </summary>
    public static uint SignFile(string path, X509Certificate2 certificate, string hashAlgorithm, string? timestampServer)
    {
        if (!string.IsNullOrEmpty(timestampServer)
            && (timestampServer.Length <= 7
                || !(timestampServer.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                     || timestampServer.StartsWith("https://", StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("The timestamp server URL must begin with http:// or https://.", nameof(timestampServer));

        string? hashOid = null;
        if (!string.IsNullOrEmpty(hashAlgorithm))
        {
            hashOid = AuthenticodeNative.FindHashOid(hashAlgorithm)
                ?? throw new ArgumentException($"The hash algorithm '{hashAlgorithm}' is not valid.", nameof(hashAlgorithm));
        }

        if (!certificate.HasPrivateKey || !SigningCertificateService.IsCodeSigning(certificate))
            throw new ArgumentException("The certificate is not suitable for code signing.", nameof(certificate));
        if (!File.Exists(path))
            throw new FileNotFoundException("The file to sign was not found.", path);

        var error = AuthenticodeNative.SignFile(Path.GetFullPath(path), certificate, timestampServer, hashOid);
        if (error == AuthenticodeNative.NTE_BAD_ALGID)
            throw new ArgumentException($"The hash algorithm '{hashAlgorithm}' is not valid.", nameof(hashAlgorithm));
        return error;
    }

    /// <summary>
    /// Signs one script for a category and verifies it. PreserveExisting keeps
    /// an already-intact signature on a third-party file; an owned file is
    /// always re-signed under its Sign switch.
    /// </summary>
    public ScriptSigningResult SignForCategory(string path, SigningPolicy policy, SigningCategory category,
        bool preserveExisting = false, X509Certificate2? certificate = null)
    {
        var normalized = SigningPolicy.Normalize(policy);
        var sign = normalized.Sign(category);
        var require = normalized.Require(category);
        var result = new ScriptSigningResult { Path = path, Category = category };

        if (!File.Exists(path))
        {
            result.Status = SigningStatus.NotApplicable;
            result.Reason = $"File not found: {path}";
            return result;
        }

        if (!sign && !require)
        {
            result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);
            return result;
        }

        var existing = ScriptSignatureVerifier.Verify(path);
        var existingAccepted = ExistingSignerAccepted(existing, normalized, certificate);
        if (existing.SignatureIntact && (preserveExisting || !sign) && existingAccepted)
        {
            // A preserved signature meets the same timestamp rule as one made here.
            if (normalized.TimestampRequired && !existing.Timestamped)
            {
                result.Status = SigningStatus.Failed;
                result.Thumbprint = existing.Thumbprint;
                result.Timestamped = false;
                result.TimestampVerified = false;
                result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);
                result.Reason = $"TimestampRequired is set but the existing signature on the {category} script carries no timestamp counter-signature.";
                return result;
            }

            result.Status = SigningStatus.ExistingSignatureValid;
            result.Thumbprint = existing.Thumbprint;
            result.Timestamped = existing.Timestamped;
            result.TimestampVerified = existing.TimestampVerified;
            result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);
            result.Reason = "Existing valid signature preserved.";
            return result;
        }

        if (!sign)
        {
            result.Status = SigningStatus.Failed;
            result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);
            result.Reason = existing.SignatureIntact && !existingAccepted
                ? $"A valid signature is required for {category}, but the existing signature is by {existing.Thumbprint}, which this host does not trust and the signing policy does not name."
                : $"A valid signature is required for {category} but the file verifies as {existing.Status}. {existing.Reason}";
            return result;
        }

        var cert = certificate ?? _certificates.Resolve(normalized);
        var timestampConfigured = !string.IsNullOrWhiteSpace(normalized.TimestampServer);

        ScriptSigningResult SigningFailed(string reason, Exception? inner = null)
        {
            if (normalized.TimestampRequired)
                throw new InvalidOperationException(
                    $"Signing {category} script '{path}' failed and a timestamp is required: {reason}", inner);
            result.Status = SigningStatus.Failed;
            result.Reason = reason;
            result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);
            return result;
        }

        // The signer reports success when the timestamp server did not answer, and the file then carries a
        // signature without a timestamp. Sign again a bounded number of times before that result is accepted.
        ScriptSignatureVerification verify;
        byte[]? untimestamped = null;
        for (var attempt = 1; ; attempt++)
        {
            uint error;
            try
            {
                error = _signer(path, cert, normalized.HashAlgorithm, timestampConfigured ? normalized.TimestampServer : null);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                           or System.Security.Cryptography.CryptographicException)
            {
                return SigningFailed(ex.Message, ex);
            }
            if (error != 0)
            {
                // A timestamp server that refuses the connection fails the signing with a network error.
                if (timestampConfigured && IsNetworkError(error))
                {
                    if (attempt < TimestampAttempts)
                    {
                        if (_timestampRetryDelay > TimeSpan.Zero) Thread.Sleep(_timestampRetryDelay);
                        continue;
                    }
                    // An earlier attempt made a valid signature without a timestamp, which the optional-timestamp
                    // policy accepts. A later failed attempt may have changed the file, so put that result back.
                    if (untimestamped is not null)
                    {
                        try { File.WriteAllBytes(path, untimestamped); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            return SigningFailed(ex.Message, ex);
                        }
                        verify = ScriptSignatureVerifier.Verify(path);
                        break;
                    }
                }
                return SigningFailed($"The operating system signer returned 0x{error:X8}: {new Win32Exception(unchecked((int)error)).Message}");
            }

            verify = ScriptSignatureVerifier.Verify(path);
            if (!timestampConfigured || verify.Timestamped || attempt >= TimestampAttempts) break;
            if (verify.SignatureIntact && !normalized.TimestampRequired) untimestamped = File.ReadAllBytes(path);
            if (_timestampRetryDelay > TimeSpan.Zero) Thread.Sleep(_timestampRetryDelay);
        }
        var (status, reason) = Classify(verify, cert.Thumbprint);
        if (verify.SignatureIntact && status == SigningStatus.Failed)
            return SigningFailed(reason);

        result.Thumbprint = verify.Thumbprint;
        result.Timestamped = verify.Timestamped;
        result.TimestampVerified = verify.TimestampVerified;
        result.Sha256 = ScriptSignatureVerifier.FileSha256Hex(path);

        if (normalized.TimestampRequired && !verify.Timestamped)
            throw new InvalidOperationException(
                $"TimestampRequired is set but the {category} script '{path}' carries no timestamp counter-signature (server '{normalized.TimestampServer}').");

        result.Status = status;
        result.Reason = reason;
        return result;
    }

    /// <summary>
    /// The rule for a signature that is already on a script and is kept: the signer chain is trusted on this host, or the
    /// signer is the certificate that the signing policy names (or the one the caller signs with). A signature that is intact only
    /// because the chain check ignores trust, such as one by a self-signed certificate of a third party, is not kept.
    /// </summary>
    internal static bool ExistingSignerAccepted(ScriptSignatureVerification existing, SigningPolicy normalizedPolicy, X509Certificate2? certificate = null)
    {
        if (!existing.SignatureIntact) return false;
        if (existing.TrustedOnThisHost) return true;
        if (string.IsNullOrEmpty(existing.Thumbprint)) return false;
        return string.Equals(existing.Thumbprint, normalizedPolicy.CertificateThumbprint, StringComparison.OrdinalIgnoreCase)
            || (certificate is not null && string.Equals(existing.Thumbprint, certificate.Thumbprint, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for a WinINet network error (12000 to 12175 as an HRESULT): no connection, a reset, a timeout.</summary>
    internal static bool IsNetworkError(uint error) => error is >= 0x80072EE0 and <= 0x80072F8F;

    /// <summary>
    /// The status a signing attempt earns from the verification that follows
    /// it: SignedAndVerified only for an intact signature by the certificate
    /// the policy resolved. An intact signature by any other certificate is
    /// one the signer did not replace.
    /// </summary>
    internal static (string Status, string Reason) Classify(ScriptSignatureVerification verify, string expectedThumbprint)
    {
        if (!verify.SignatureIntact)
            return (SigningStatus.Failed, $"Signature verification returned {verify.Status}. {verify.Reason}");
        if (!string.Equals(verify.Thumbprint, expectedThumbprint, StringComparison.OrdinalIgnoreCase))
            return (SigningStatus.Failed,
                $"The file carries a signature by {verify.Thumbprint}, not by the selected certificate {expectedThumbprint.ToUpperInvariant()}; the signer did not replace it.");
        return (SigningStatus.SignedAndVerified, verify.TrustedOnThisHost
            ? ""
            : "Signature is intact; the signer chain is not trusted on this host, which says nothing about endpoint trust.");
    }

    /// <summary>
    /// Signs and verifies a throwaway script without publishing anything.
    /// The signing call runs on its own thread with a timeout, so a key that
    /// waits for a PIN or a hardware token blocks that thread, not the caller.
    /// Expected failures are returned, not thrown.
    /// </summary>
    public SigningConfigurationTestResult TestConfiguration(SigningPolicy policy, TimeSpan? timeout = null)
    {
        var normalized = SigningPolicy.Normalize(policy);
        var limit = timeout ?? TimeSpan.FromSeconds(30);
        var result = new SigningConfigurationTestResult
        {
            Thumbprint = normalized.CertificateThumbprint,
            StoreLocation = normalized.StoreLocation,
            HashAlgorithm = normalized.HashAlgorithm,
            TimestampServer = normalized.TimestampServer,
            TimestampRequired = normalized.TimestampRequired
        };

        X509Certificate2 cert;
        try { cert = _certificates.Resolve(normalized); }
        catch (SigningCertificateUnavailableException ex)
        {
            result.Reason = ex.Message;
            return result;
        }

        result.Subject = cert.Subject;
        result.Issuer = cert.Issuer;
        result.NotAfter = cert.NotAfter;
        result.MayPrompt = SigningCertificateService.ReadPrivateKeyInfo(cert).MayPrompt;

        var temp = ScriptSignatureVerifier.NewTempScriptPath();
        File.WriteAllText(temp, "Write-Output 'AppPackager signing test'\r\nexit 0", new ASCIIEncoding());

        var timestamp = string.IsNullOrWhiteSpace(normalized.TimestampServer) ? null : normalized.TimestampServer;
        var signing = Task.Factory.StartNew(
            () => _signer(temp, cert, normalized.HashAlgorithm, timestamp),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            if (!signing.Wait(limit))
            {
                result.TimedOut = true;
                result.Reason = $"Signing did not complete within {(int)limit.TotalSeconds} seconds; the private key may require interactive confirmation.";
                signing.ContinueWith(_ => ScriptSignatureVerifier.TryDelete(temp), TaskScheduler.Default);
                return result;
            }
        }
        catch (AggregateException ex)
        {
            result.Reason = ex.InnerException?.Message ?? "Signing failed.";
            ScriptSignatureVerifier.TryDelete(temp);
            return result;
        }

        try
        {
            var verify = ScriptSignatureVerifier.Verify(temp);
            result.SignatureStatus = verify.Status;
            result.SignatureIntact = verify.SignatureIntact;
            result.TrustedOnThisHost = verify.TrustedOnThisHost;
            result.StatusMessage = verify.Reason;
            result.Timestamped = verify.Timestamped;
            result.TimestampVerified = verify.TimestampVerified;

            if (normalized.TimestampRequired && !verify.TimestampVerified)
            {
                result.Reason = "A timestamp is required but no verifiable timestamp counter-signature was produced.";
                return result;
            }
            if (!verify.SignatureIntact)
            {
                result.Reason = $"Signature verification returned {verify.Status}. {verify.Reason}";
                return result;
            }
            if (!verify.TrustedOnThisHost)
                result.Reason = "Signature is intact; the signer chain is not trusted on this host. Endpoints need the publisher trust chain.";
            result.Ok = true;
            return result;
        }
        finally
        {
            ScriptSignatureVerifier.TryDelete(temp);
        }
    }
}
