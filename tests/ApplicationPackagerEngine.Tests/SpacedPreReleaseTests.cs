using System.Globalization;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Supersedence;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A pre-release word after a space ("2.5 beta", "2.5 Preview", "2.5 RC1") is read as the numbers before it and is older than the
/// release with the same numbers, as the PowerShell app reads it. The reading is the same as "2.5-beta".
/// </summary>
public sealed class SpacedPreReleaseTests
{
    private static LineApplication App(string id, string title, string version, bool expired = false) =>
        new(id, title, version, expired, [new LineDeploymentType(id + "1", title + " - x64")]);

    [Theory]
    [InlineData("2.5 Preview", "2.5")]
    [InlineData("2.5 beta", "2.5")]
    [InlineData("2.5  BETA  ", "2.5")]
    [InlineData("2.5 beta 2", "2.5")]
    [InlineData("2.5 RC1", "2.5")]
    [InlineData("2.5 rc.2", "2.5")]
    [InlineData("2.5 alpha", "2.5")]
    [InlineData("3.1.0 esr", "3.1.0")]
    [InlineData(" 2.5 ", "2.5")]
    [InlineData("2.5-beta", "2.5")]
    public void ASpacedPreReleaseWordIsDroppedWithTheSpaceBeforeIt(string input, string expected)
    {
        Assert.Equal(expected, VersionCompare.Normalize(input));
        Assert.NotNull(VersionCompare.Comparable(input));
    }

    [Theory]
    [InlineData("2.5 beta")]
    [InlineData("2.5 Preview")]
    [InlineData("2.5 RC1")]
    [InlineData("2.5 alpha 3")]
    [InlineData("2.5  beta")]
    [InlineData("2.5-beta")]
    [InlineData("2.5-rc.1")]
    public void APreReleaseIsOlderThanItsRelease(string preRelease)
    {
        Assert.True(VersionCompare.IsPreRelease(preRelease));
        Assert.Equal(-1, VersionCompare.CompareSupersedence(preRelease, "2.5"));
        Assert.Equal(1, VersionCompare.CompareSupersedence("2.5", preRelease));
        Assert.Equal(0, VersionCompare.CompareSupersedence(preRelease, preRelease));
    }

    [Theory]
    [InlineData("2.5 esr")]
    [InlineData("2.5-x64")]
    [InlineData("2.5-arm64")]
    [InlineData("2.5 (64-bit)")]
    [InlineData("2.5-64-bit")]
    [InlineData("2.5-bit")]
    [InlineData("2.5")]
    public void AnArchitectureOrChannelWordIsNoPreRelease(string text)
    {
        Assert.False(VersionCompare.IsPreRelease(text));
        Assert.Equal(0, VersionCompare.CompareSupersedence(text, "2.5"));
    }

    [Fact]
    public void ThePlainCompareOfTheSiteCheckStaysTheSame()
    {
        Assert.Equal(0, VersionCompare.Compare("2.5 beta", "2.5"));
        Assert.Equal(0, VersionCompare.CompareStrict("2.5 beta", "2.5"));
    }

    [Fact]
    public void TheOldApplicationWhoseVersionIsTwoPointFivePreviewIsSuperseded()
    {
        var result = SupersedenceLookup.Choose([App("1", "Vendor App Preview", "2.5 Preview")], "Vendor App 2.6", "2.6");

        Assert.Equal("1", result.Old!.CiId);
    }

    [Fact]
    public void ABetaIsReadAsThePackagedVersion()
    {
        var result = SupersedenceLookup.Choose([App("1", "Vendor App 2.4", "2.4")], "Vendor App 2.5 beta", "2.5 beta");

        Assert.Equal("1", result.Old!.CiId);
    }

    [Fact]
    public void ABetaIsOlderThanItsReleaseAndTheReleaseIsNotOlderThanTheBeta()
    {
        Assert.Equal("1", SupersedenceLookup.Choose([App("1", "Vendor App 2.5 beta", "2.5 beta")], "Vendor App 2.5", "2.5").Old!.CiId);
        Assert.Null(SupersedenceLookup.Choose([App("1", "Vendor App 2.5", "2.5")], "Vendor App 2.5 beta", "2.5 beta").Old);
    }

    [Fact]
    public void TheReleaseIsPickedOverItsBetaAsTheHighestOlderVersion()
    {
        var apps = new[] { App("1", "Vendor App 2.5 beta", "2.5 beta"), App("2", "Vendor App 2.5", "2.5"), App("3", "Vendor App 2.5 rc 1", "2.5 rc 1") };

        var result = SupersedenceLookup.Choose(apps, "Vendor App 2.6", "2.6");

        Assert.Equal("2", result.Old!.CiId);
    }

    [Fact]
    public void TheVersionOrderPutsAPreReleaseBeforeItsRelease() =>
        Assert.Equal(["2.4", "2.5 beta", "2.5", "2.5.1"],
            new[] { "2.5.1", "2.5", "2.5 beta", "2.4" }.Order(VersionOrder.Instance));

    [Fact]
    public void ThePreReleaseWordIsReadInCapitalLettersUnderTheTurkishCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal("2.5", VersionCompare.Normalize("2.5 PREVIEW 3"));
            Assert.Equal("2.5", VersionCompare.Normalize("2.5 RC1"));
            Assert.True(VersionCompare.IsPreRelease("2.5 PREVIEW 3"));
            Assert.True(VersionCompare.IsPreRelease("2.5-BETA"));
            Assert.Equal(-1, VersionCompare.CompareSupersedence("2.5 PREVIEW 3", "2.5"));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>The plain compare of the update check reads a pre-release as its numbers: an update check offers 2.5 rc.2 over 2.4.</summary>
    [Theory]
    [InlineData("2.5 beta 2", "2.5", 0)]
    [InlineData("2.5 rc.2", "2.5", 0)]
    [InlineData("2.5 Preview 3", "2.5", 0)]
    [InlineData("2.4", "2.5 rc.2", -1)]
    [InlineData("2.4", "2.5 beta 2", -1)]
    [InlineData("2.4", "2.5 Preview 3", -1)]
    [InlineData("2.5 rc.2", "2.4", 1)]
    [InlineData("2.5 rc.2", "2.6", -1)]
    public void ThePlainCompareReadsASpacedPreReleaseAsItsNumbers(string a, string b, int expected)
    {
        Assert.Equal(expected, VersionCompare.Compare(a, b));
        Assert.Equal(expected, VersionCompare.CompareStrict(a, b));
    }
}
