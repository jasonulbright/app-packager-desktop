using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Tests;

public class PublishAllStateTests
{
    [Fact]
    public void NoSystemInUseDisablesPublishAll()
    {
        var (enabled, tip, target) = PublishAllState.For(new SystemsInUse { ConfigMgr = false, Intune = false, Wsus = false });
        Assert.False(enabled);
        Assert.Equal("", target);
        Assert.StartsWith("Needs setup before it publishes. No system is in use", tip);
    }

    [Theory]
    [InlineData(true, false, false, PublishRunTargets.ConfigMgr)]
    [InlineData(false, true, false, PublishRunTargets.IntuneOnly)]
    [InlineData(false, false, true, PublishRunTargets.WsusOnly)]
    [InlineData(true, true, false, PublishRunTargets.ConfigMgrAndIntune)]
    [InlineData(true, false, true, PublishRunTargets.ConfigMgrAndWsus)]
    [InlineData(false, true, true, PublishRunTargets.IntuneAndWsus)]
    [InlineData(true, true, true, PublishRunTargets.ConfigMgrAndIntuneAndWsus)]
    public void PublishAllTargetsEveryEnabledSystem(bool configMgr, bool intune, bool wsus, string expected)
    {
        var (enabled, tip, target) = PublishAllState.For(new SystemsInUse { ConfigMgr = configMgr, Intune = intune, Wsus = wsus });
        Assert.True(enabled);
        Assert.Equal(expected, target);
        Assert.Contains(new DestinationSet(configMgr, wsus, intune).Describe(), tip);
        Assert.StartsWith("Shows the plan, then publishes the selected applications to ", tip);
        Assert.EndsWith(" after you confirm.", tip);
    }

    [Fact]
    public void EveryReadinessCombinationGivesATipOfFiveToTwentyFiveWordsInTheThirdPerson()
    {
        // M1 of the third delta review: the tip once held the long reasons of every blocked system (35 to 46 words).
        var seen = 0;
        foreach (var configMgr in new[] { false, true })
            foreach (var intune in new[] { false, true })
                foreach (var wsus in new[] { false, true })
                    foreach (var ready in new[] { false, true })
                    {
                        var readiness = new PublishReadiness(new SystemsInUse { ConfigMgr = configMgr, Intune = intune, Wsus = wsus },
                            ready, ready ? "MCM" : "", ready ? @"\\cm01\share" : "", ready ? "t" : "", ready ? "c" : "", ready, ready ? "wsus01" : "");
                        var (enabled, tip, _) = PublishAllState.For(readiness);
                        var words = tip.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                        Assert.InRange(words, 5, 25);
                        Assert.Matches("^(Shows|Needs) ", tip);
                        Assert.DoesNotContain("The Configuration Manager console", tip);
                        if (!enabled && (configMgr || intune || wsus)) Assert.Contains("Not ready: ", tip);
                        seen++;
                    }
        Assert.Equal(16, seen);
    }

    [Fact]
    public void ThreeBlockedSystemsAreNamedOnceEachInOrder()
    {
        var readiness = new PublishReadiness(new SystemsInUse { ConfigMgr = true, Intune = true, Wsus = true }, false, "", "", "", "", false, "");
        Assert.Equal("Needs setup before it publishes. Not ready: ConfigMgr, Intune and WSUS. Open Settings to set each one.", PublishAllState.For(readiness).ToolTip);
    }
}
