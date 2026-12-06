using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The target names and their destination sets. DeploymentTargetGate and DeploymentTargetActionState are gone: nothing called them, and the run gate lives in PublishActionState.
/// </summary>
public sealed class DeploymentTargetsTests
{
    [Theory]
    [InlineData(null, DeploymentTargets.ContentOnly)]
    [InlineData("", DeploymentTargets.ContentOnly)]
    [InlineData("nonsense", DeploymentTargets.ContentOnly)]
    [InlineData("MECM", DeploymentTargets.Mecm)]
    [InlineData("MECMAndIntune", DeploymentTargets.MecmAndIntune)]
    [InlineData("IntuneOnly", DeploymentTargets.IntuneOnly)]
    [InlineData("intuneonly", DeploymentTargets.IntuneOnly)]
    [InlineData("IntuneAndWSUS", DeploymentTargets.IntuneAndWsus)]
    [InlineData("configmgrandintuneandwsus", DeploymentTargets.MecmAndIntuneAndWsus)]
    public void NormalizeKeepsKnownNamesAndNeverReadsAnUnknownValueAsConfigMgr(string? stored, string expected)
        => Assert.Equal(expected, DeploymentTargets.Normalize(stored));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("nonsense")]
    [InlineData("ConfigMgrAndNothing")]
    public void AnEmptyOrUnknownTargetSelectsNoDestination(string? stored)
    {
        var set = DestinationSet.FromTarget(stored);

        Assert.False(set.ConfigMgr);
        Assert.False(set.Any);
        Assert.False(DeploymentTargets.IsKnown(stored));
        Assert.True(DeploymentTargets.SkipsMecm(stored));
        Assert.False(DeploymentTargets.PublishesToIntune(stored));
        Assert.False(DeploymentTargets.PublishesToWsus(stored));
        Assert.Null(DestinationSet.TryFromTarget(stored));
    }

    [Theory]
    [InlineData(DeploymentTargets.Mecm, true, false, false, "ConfigMgr")]
    [InlineData(DeploymentTargets.IntuneOnly, false, false, true, "Intune")]
    [InlineData(DeploymentTargets.WsusOnly, false, true, false, "WSUS")]
    [InlineData(DeploymentTargets.MecmAndIntune, true, false, true, "ConfigMgr and Intune")]
    [InlineData(DeploymentTargets.MecmAndWsus, true, true, false, "ConfigMgr and WSUS")]
    [InlineData(DeploymentTargets.IntuneAndWsus, false, true, true, "Intune and WSUS")]
    [InlineData(DeploymentTargets.MecmAndIntuneAndWsus, true, true, true, "ConfigMgr, Intune and WSUS")]
    [InlineData(DeploymentTargets.ContentOnly, false, false, false, "no destination")]
    public void EveryTargetNameMapsOneToOneToItsDestinationsAndLabel(string target, bool configMgr, bool wsus, bool intune, string label)
    {
        var set = new DestinationSet(configMgr, wsus, intune);

        Assert.Equal(set, DestinationSet.FromTarget(target));
        Assert.Equal(configMgr, !DeploymentTargets.SkipsMecm(target));
        Assert.Equal(wsus, DeploymentTargets.PublishesToWsus(target));
        Assert.Equal(intune, DeploymentTargets.PublishesToIntune(target));
        Assert.Equal(label, DeploymentTargets.Label(target));
        if (set.Any) Assert.Equal(target, set.ToTargetName());
    }

    [Fact]
    public void TheSevenNamesCoverEveryNonEmptyCombinationOnce()
    {
        var sets = DeploymentTargets.Names.Select(DestinationSet.FromTarget).ToList();

        Assert.Equal(7, sets.Distinct().Count());
        Assert.All(sets, s => Assert.True(s.Any));
    }

    [Fact]
    public void TheFiveEarlierNamesAreWrittenExactlyAsBefore()
    {
        Assert.Equal("ConfigMgr", new DestinationSet(true, false, false).ToTargetName());
        Assert.Equal("ConfigMgrAndIntune", new DestinationSet(true, false, true).ToTargetName());
        Assert.Equal("IntuneOnly", new DestinationSet(false, false, true).ToTargetName());
        Assert.Equal("ConfigMgrAndWSUS", new DestinationSet(true, true, false).ToTargetName());
        Assert.Equal("WSUSOnly", new DestinationSet(false, true, false).ToTargetName());
        Assert.Equal("IntuneAndWSUS", new DestinationSet(false, true, true).ToTargetName());
        Assert.Equal("ConfigMgrAndIntuneAndWSUS", new DestinationSet(true, true, true).ToTargetName());
    }
}
