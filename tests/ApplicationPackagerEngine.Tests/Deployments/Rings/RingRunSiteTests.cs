using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.Deployments.Rings;

/// <summary>Two sites can share one runs folder. A site never marks the rings of a run of another site Removed.</summary>
public sealed class RingRunSiteTests
{
    private static DeployableObject Package => DeploymentHarness.Package;

    private static RingPlan Plan => RingHarness.ThreeRings(hold: true) with { Rings = [.. RingHarness.ThreeRings().Rings.Select(r => r with { SuccessThresholdPercent = null })] };

    private static async Task<(RingHarness Harness, RingRun Run)> StartedOnMcmAsync()
    {
        var h = new RingHarness { ConnectedSite = "mcm" };
        var created = await h.CreateRunAsync(Plan, Package);
        Assert.True(created.Succeeded, created.Message);
        return (h, h.Run(created.Run!.RunId));
    }

    /// <summary>Rewrites the file of a run as another site, an earlier version or another tool left it.</summary>
    private static string Rewrite(RingHarness h, RingRun run, Action<JsonObject> change)
    {
        var path = Path.Combine(h.RunsFolder, run.FileName);
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(json);
        File.WriteAllText(path, json.ToJsonString());
        return File.ReadAllText(path);
    }

    [Fact]
    public async Task ANewRunRecordsTheSiteItWasStartedOn()
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;

        Assert.Equal("MCM", run.SiteCode);
        Assert.Equal("MCM", (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName)))!["SiteCode"]);
    }

    [Theory]
    [InlineData(RingChangeKind.Promote)]
    [InlineData(RingChangeKind.UndoRun)]
    [InlineData(RingChangeKind.CloseRun)]
    public async Task AnotherSiteCannotChangeTheRun(RingChangeKind kind)
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;
        var before = File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName));
        h.ConnectedSite = "PR1";

        var refused = await Assert.ThrowsAsync<DeploymentServiceException>(() => h.PrepareAsync(RingHarness.Request(kind, run.RunId, 2)));

        Assert.Contains("belongs to site MCM", refused.Message);
        Assert.Equal(before, File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName)));
    }

    [Fact]
    public async Task AnotherSiteCannotReconcileTheRunAndShowsNoCountsOfItsOwn()
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;
        var before = File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName));
        h.ConnectedSite = "PR1";

        var refused = await Assert.ThrowsAsync<DeploymentServiceException>(() => h.Service.ReconcileAsync(run.RunId, CancellationToken.None));
        var counts = await h.Service.LiveCountsAsync(run, CancellationToken.None);

        Assert.Contains("belongs to site MCM", refused.Message);
        Assert.All(counts, c => Assert.Equal(RingLiveStates.Error, c.State));
        Assert.Equal(before, File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName)));
    }

    [Fact]
    public async Task ARunWithNoSiteThatThisSiteCannotPlaceKeepsItsRings()
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;
        var before = Rewrite(h, run, json =>
        {
            json.Remove("SiteCode");
            json["Rings"]![0]!["DeploymentID"] = "PR120001";
            json["Rings"]![0]!["CollectionID"] = "PR100012";
        });

        var ring = (await h.Service.ReconcileAsync(run.RunId, CancellationToken.None)).Rings[0];

        Assert.Equal(RingStatuses.Created, ring.Status);
        Assert.Contains("records no site", ring.Note);
        Assert.Equal(before, File.ReadAllText(Path.Combine(h.RunsFolder, run.FileName)));
    }

    [Theory]
    [InlineData("PR100012", false, RingStatuses.Creating)]
    [InlineData(RingHarness.C2, false, RingStatuses.Held)]
    [InlineData("PR100012", true, RingStatuses.Held)]
    public async Task ACreatingRingOfARunWithNoSiteReturnsToHeldOnlyOnASiteThatCanPlaceTheRun(string collection, bool deploymentHere, string after)
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;
        Rewrite(h, run, json =>
        {
            json.Remove("SiteCode");
            if (!deploymentHere)
            {
                json["Rings"]![0]!["DeploymentID"] = "PR120001";
                json["Rings"]![0]!["CollectionID"] = "PR100012";
            }
            var ring = json["Rings"]![1]!;
            ring["Status"] = RingStatuses.Creating;
            ring["CollectionID"] = collection;
            ring["CreatingAtUtc"] = h.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            ring["CreatingBy"] = RingHarness.Account;
        });
        h.UtcNow = h.UtcNow.AddMinutes(6);

        var rings = (await h.Service.ReconcileAsync(run.RunId, CancellationToken.None)).Rings;

        Assert.Equal(after, rings[1].Status);
    }

    [Fact]
    public async Task ARunWithNoSiteWhoseCollectionIsOnThisSiteStillMarksAGoneDeploymentRemoved()
    {
        var (h, run) = await StartedOnMcmAsync();
        using var harness = h;
        Rewrite(h, run, json =>
        {
            json.Remove("SiteCode");
            json["Rings"]![0]!["DeploymentID"] = "MCM2FFFF";
        });

        var ring = (await h.Service.ReconcileAsync(run.RunId, CancellationToken.None)).Rings[0];

        Assert.Equal(RingStatuses.Removed, ring.Status);
    }
}
