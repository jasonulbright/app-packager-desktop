using System.Text;
using ApplicationPackagerEngine.Models.Signing;
using ApplicationPackagerEngine.Services.Signing;

namespace ApplicationPackagerEngine.Tests.Signing;

/// <summary>
/// A signature that is already on a script is kept only when its signer chain is trusted on this host, or when the signer is the
/// certificate that the signing policy names. A signature that is intact only because the check ignores trust is not kept.
/// </summary>
[Collection(SigningCollection.Name)]
public sealed class ExistingSignerRuleTests(SigningCertificateFixture fixture)
{
    private readonly ScriptSigningService _service = new();

    private string NewScript()
    {
        var path = Path.Combine(fixture.NewDirectory("existing"), "tool.ps1");
        File.WriteAllText(path, "Write-Output 'tool'\r\nexit 0", new ASCIIEncoding());
        return path;
    }

    private static ScriptSignatureVerification Verification(bool intact, bool trusted, string thumbprint) =>
        new() { SignatureIntact = intact, TrustedOnThisHost = trusted, Thumbprint = thumbprint };

    [Theory]
    [InlineData(true, true, "AA", "", true)]
    [InlineData(true, false, "AA", "", false)]
    [InlineData(true, false, "AA", "BB", false)]
    [InlineData(true, false, "AA", "AA", true)]
    [InlineData(false, true, "AA", "AA", false)]
    [InlineData(true, false, "", "", false)]
    public void TheRuleIsHostTrustOrThePolicyThumbprint(bool intact, bool trusted, string signer, string policyThumbprint, bool accepted)
    {
        var policy = new SigningPolicy { CertificateThumbprint = policyThumbprint };

        Assert.Equal(accepted, ScriptSigningService.ExistingSignerAccepted(Verification(intact, trusted, signer), SigningPolicy.Normalize(policy)));
    }

    [Fact]
    public void ARequiredSignatureFromAnotherUntrustedSignerIsRefused()
    {
        var path = NewScript();
        Assert.Equal(SigningStatus.SignedAndVerified,
            _service.SignForCategory(path, fixture.Policy(sd: true, thumbprint: fixture.SecondThumbprint), SigningCategory.Detection).Status);

        var result = _service.SignForCategory(path, fixture.Policy(rd: true), SigningCategory.Detection);

        Assert.Equal(SigningStatus.Failed, result.Status);
        Assert.Contains("does not trust", result.Reason);
        Assert.Contains(fixture.SecondThumbprint, result.Reason);
    }

    [Fact]
    public void ARequiredSignatureFromTheSignerThatThePolicyNamesIsKept()
    {
        var path = NewScript();
        _service.SignForCategory(path, fixture.Policy(sd: true, thumbprint: fixture.SecondThumbprint), SigningCategory.Detection);
        var before = File.ReadAllBytes(path);

        var result = _service.SignForCategory(path, fixture.Policy(rd: true, thumbprint: fixture.SecondThumbprint), SigningCategory.Detection);

        Assert.Equal(SigningStatus.ExistingSignatureValid, result.Status);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void APreservedThirdPartySignatureFromAnUntrustedSignerIsReplacedWhenTheCategorySigns()
    {
        var path = NewScript();
        _service.SignForCategory(path, fixture.Policy(sp: true, thumbprint: fixture.SecondThumbprint), SigningCategory.Deployment);

        var result = _service.SignForCategory(path, fixture.Policy(sp: true), SigningCategory.Deployment, preserveExisting: true);

        Assert.Equal(SigningStatus.SignedAndVerified, result.Status);
        Assert.Equal(fixture.Thumbprint, result.Thumbprint);
    }
}
