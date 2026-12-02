using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests.SiteHygiene;

/// <summary>
/// A missing application is proof of a deletion only when the account sees every application: an account with a limited security scope gets no
/// error for an application outside its scope, and the query returns nothing. The scope read, SUP-01, DEP-01, the inventory, the plan and the
/// write of the SUP-01 fix, through the real script and the stub site; the relationship tree and the skipped checks of a failed read.
/// </summary>
public sealed class SiteHygieneAccountScopeTests
{
    private const string Scope = "ScopeId_89DF871C-6222-4BDF-8BB7-75CBCCF9821E";
    private const string NewModel = Scope + "/Application_aaaa0000-0000-4000-8000-000000000001";
    private const string GoneModel = Scope + "/Application_dead0001-0000-4000-8000-000000000001";
    private const string LimitedText = "limited security scope";

    private static JsonObject Perm(string category, string categoryName, string roleId, string roleName, int type = 29) =>
        new() { ["CategoryID"] = category, ["CategoryName"] = categoryName, ["CategoryTypeID"] = type, ["RoleID"] = roleId, ["RoleName"] = roleName };

    private static JsonObject User(string logon, params JsonObject[] permissions) => new() { ["LogonName"] = logon, ["Permissions"] = new JsonArray(permissions.Select(p => (JsonNode)p).ToArray()) };

    private static void SetUsers(JsonObject state, params JsonObject[] users) => state["Options"]!["ScopeUsers"] = new JsonArray(users.Select(u => (JsonNode)u).ToArray());

    private static JsonObject AppRow(string model, int ci, string name) => new()
    {
        ["CI_ID"] = ci.ToString(), ["ModelID"] = (ci + 1000).ToString(), ["ModelName"] = model, ["LocalizedDisplayName"] = name, ["IsLatest"] = true,
        ["IsDeployed"] = "False", ["IsExpired"] = "False", ["IsSuperseded"] = "False", ["IsSuperseding"] = "False", ["IsEnabled"] = "True", ["HasContent"] = "True",
        ["Manufacturer"] = "Lab", ["SoftwareVersion"] = "1.0", ["DateCreated"] = "2026-10-01T00:00:00", ["NumberOfDeploymentTypes"] = "1", ["CIVersion"] = "1"
    };

    /// <summary>The CM01 rows plus one superseding application whose definition holds one rule that points at an application the site does not return.</summary>
    private static JsonObject BrokenState()
    {
        var state = SiteHygieneFixtures.StubState();
        state["Classes"]!["SMS_Application"]!.AsArray().Add(AppRow(NewModel, 16790001, "ZZ-Superseding"));
        state["Supersedence"]!.AsObject()[NewModel] = new JsonArray(
            new JsonObject { ["Dt"] = "DeploymentType_A", ["Title"] = "DT A", ["RuleId"] = "DTRule_1", ["Ref"] = GoneModel },
            new JsonObject { ["Dt"] = "DeploymentType_A", ["Title"] = "DT A", ["RuleId"] = "DTRule_2", ["Ref"] = NewModel });
        return state;
    }

    private static HygieneFinding Sup01(HygieneScanResult result) => Assert.Single(result.Findings, f => f.CheckId == "SUP-01" && f.ObjectKey == NewModel + "|" + GoneModel);

    private static string[] RuleIds(StubHygieneSite site) => site.State["Supersedence"]![NewModel]!.AsArray().Select(r => (string)r!["RuleId"]!).ToArray();

    private static async Task<HygieneFinding> ScanWith(Action<JsonObject>? configure, Action<StubHygieneSite>? beforeScan = null)
    {
        var state = BrokenState();
        configure?.Invoke(state);
        using var h = new SiteHygieneHarness(state);
        beforeScan?.Invoke(h.Site);
        return Sup01(await h.ScanAsync("AppRelationships"));
    }

    private static void AssertSeen(HygieneFinding f)
    {
        Assert.Equal(HygieneSeverity.Error, f.Severity);
        Assert.Equal(HygieneFixKind.ClearBrokenSupersedence, f.FixKind);
        Assert.Contains("no longer exists in the site", f.Evidence);
    }

    private static void AssertNotVisible(HygieneFinding f, string limit)
    {
        Assert.Equal(HygieneSeverity.Info, f.Severity);
        Assert.Equal(HygieneFixKind.None, f.FixKind);
        Assert.True(string.IsNullOrEmpty(f.FixText));
        Assert.Contains("cannot find", f.Evidence);
        Assert.Contains("not reported as deleted", f.Evidence);
        Assert.Contains(limit, f.Evidence);
        Assert.DoesNotContain("no longer exists", f.Evidence);
    }

    [Fact]
    public async Task AnAccountWithTheAllScopeAndARoleThatReadsApplicationsSeesEveryApplication()
    {
        AssertSeen(await ScanWith(null));
        AssertSeen(await ScanWith(s => SetUsers(s, User("$me", Perm("SMS00ALL", "All", "SMS0002R", "Read-only Analyst")))));
    }

    [Fact]
    public async Task TheAllScopeWithAReadRoleCountsEvenWhenAnotherScopeHasARoleWithoutApplicationRead()
    {
        AssertSeen(await ScanWith(s => SetUsers(s, User("$me", Perm("SCOPE1", "Sales", "SMS0004R", "Asset Manager"), Perm("SMS00ALL", "All", "SMS0001R", "Full Administrator")))));
    }

    [Fact]
    public async Task TheAllScopeWithOnlyARoleThatCannotReadApplicationsStaysLimited()
    {
        var f = await ScanWith(s => SetUsers(s, User("$me", Perm("SCOPE1", "Sales", "SMS0009R", "Application Administrator"), Perm("SMS00ALL", "All", "SMS0004R", "Asset Manager"))));
        AssertNotVisible(f, LimitedText);
        Assert.Contains("cannot read applications", f.Evidence);
        Assert.Contains("Sales with Application Administrator", f.Evidence);
    }

    [Fact]
    public async Task ARoleWithApplicationReadOnAnotherScopeOrOnACollectionDoesNotCount()
    {
        var f = await ScanWith(s => SetUsers(s, User("$me", Perm("SCOPE1", "Sales", "SMS0009R", "Application Administrator"), Perm("SMS00ALL", "All Systems", "SMS0001R", "Full Administrator", 1))));
        AssertNotVisible(f, LimitedText);
    }

    [Fact]
    public async Task AGrantedMaskThatIsNegativeIsReadAsItsBitsAndNeverThrows()
    {
        // 0xFFFFFFFF as a signed value has bit 0 set; -2 has it clear.
        AssertSeen(await ScanWith(s => SetUsers(s, User("$me", Perm("SMS00ALL", "All", "SMS0010R", "Negative with read")))));
        AssertNotVisible(await ScanWith(s => SetUsers(s, User("$me", Perm("SMS00ALL", "All", "SMS0011R", "Negative without read")))), "cannot read applications");
    }

    [Fact]
    public async Task ARoleThatCannotBeReadMakesTheAccountLimitedAndSaysSo()
    {
        var f = await ScanWith(s => SetUsers(s, User("$me", Perm("SMS00ALL", "All", "SMS9999R", "Unknown role"))));
        AssertNotVisible(f, "roles of the account could not be read");
    }

    [Fact]
    public async Task AnAccountWithoutAnAdministrativeUserIsNotConfirmed()
    {
        var f = await ScanWith(s => SetUsers(s, User("CONTOSO\\other", Perm("SMS00ALL", "All", "SMS0001R", "Full Administrator"))));
        AssertNotVisible(f, "was not found in the site");
    }

    [Fact]
    public async Task AFailedLookupOfTheAdministrativeUsersIsNotConfirmedAndTheProviderTextStaysOut()
    {
        var f = await ScanWith(null, site => site.Fail("cmd:Get-CMAdministrativeUser"));
        AssertNotVisible(f, "security scopes of the account could not be read");
        Assert.DoesNotContain("SECRET", f.Evidence);
    }

    [Fact]
    public async Task ADependencyOnAMissingApplicationIsInfoWithoutAFixForALimitedAccountAndAnErrorOtherwise()
    {
        string[] app = ["CI_ID", "ModelID", "ModelName", "LocalizedDisplayName", "IsDeployed", "IsExpired", "IsSuperseded", "IsSuperseding", "IsEnabled", "HasContent", "Manufacturer", "SoftwareVersion", "DateCreated", "NumberOfDeploymentTypes", "CIVersion"];
        string[] rel = ["FromApplicationCIID", "FromDeploymentTypeCIID", "ToApplicationCIID", "ToDeploymentTypeCIID", "RelationType"];
        HygieneSiteRead Read(string limit) => SiteHygieneParity.EmptySite()
            .Put("Applications", app, ["1", "1001", "ScopeId_X/Application_A", "A", "False", "False", "False", "False", "True", "True", "Contoso", "1.0", "2026-01-01T00:00:00", "1", "1"])
            .Put("AppRelations", rel, ["1", "11", "999", "991", "10"])
            .WithAccountScope(limit);

        var seen = Assert.Single(SiteHygieneParity.Native(Read(""), "AppRelationships").Findings, f => f.CheckId == "DEP-01");
        Assert.Equal(HygieneSeverity.Error, seen.Severity);
        Assert.Contains("no longer exists", seen.Evidence);

        var limited = Assert.Single(SiteHygieneParity.Native(Read("The account has a limited security scope (Sales)."), "AppRelationships").Findings, f => f.CheckId == "DEP-01");
        Assert.Equal(HygieneSeverity.Info, limited.Severity);
        Assert.Equal(HygieneFixKind.None, limited.FixKind);
        Assert.Contains("not reported as deleted", limited.Evidence);
    }

    [Fact]
    public void TheInventoryReadsAReferenceTheAccountCannotSeeAsNotVisibleAndOtherwiseAsOrphaned()
    {
        string[] rel = ["FromApplicationCIID", "FromDeploymentTypeCIID", "ToApplicationCIID", "ToDeploymentTypeCIID", "RelationType"];
        string[] app = ["CI_ID", "ModelID", "ModelName", "LocalizedDisplayName", "IsEnabled", "IsExpired", "HasContent"];
        HygieneSiteRead Read(string limit) => SiteHygieneParity.EmptySite()
            .Put("Applications", app, ["1", "1001", "ScopeId_X/Application_A", "A", "True", "False", "True"])
            .Put("AppRelations", rel, ["1", "11", "999", "991", "15"])
            .WithAccountScope(limit);

        Assert.Equal(RelationHealth.Orphaned, Assert.Single(HygieneChecks.Inventory(Read("")).Edges).Health);
        Assert.Equal(RelationHealth.NotVisible, Assert.Single(HygieneChecks.Inventory(Read("The account has a limited security scope (Sales).")).Edges).Health);
        Assert.Equal("Not Visible", RelationHealth.NotVisible);
    }

    [Fact]
    public void ASetThatCannotBeReadMakesSup01NotRunNeverADeletedApplication()
    {
        var read = SiteHygieneParity.EmptySite();
        read.Tables[HygieneSets.AccountScope] = new HygieneTable(HygieneSets.AccountScope, []) { State = HygieneSetStates.Failed, Failure = "error" };
        var (findings, checks) = SiteHygieneParity.Native(read, "AppRelationships");
        Assert.Equal(HygieneCheckStates.NotRun, checks.Single(c => c.CheckId == "SUP-01").State);
        Assert.DoesNotContain(findings, f => f.CheckId == "SUP-01");
    }

    [Fact]
    public void ANotReadScopeLeavesTheOtherRelationshipChecksAndTheInventoryWorking()
    {
        string[] rel = ["FromApplicationCIID", "FromDeploymentTypeCIID", "ToApplicationCIID", "ToDeploymentTypeCIID", "RelationType"];
        string[] app = ["CI_ID", "ModelID", "ModelName", "LocalizedDisplayName", "IsEnabled", "IsExpired", "HasContent", "Manufacturer"];
        var read = SiteHygieneParity.EmptySite()
            .Put("Applications", app, ["1", "1001", "ScopeId_X/Application_A", "A", "True", "False", "True", ""], ["2", "1002", "ScopeId_X/Application_B", "B", "False", "False", "True", "Contoso"])
            .Put("AppRelations", rel, ["1", "11", "999", "991", "10"], ["1", "11", "2", "21", "15"]);
        read.Tables[HygieneSets.AccountScope] = new HygieneTable(HygieneSets.AccountScope, []) { State = HygieneSetStates.Failed, Failure = "error" };

        var (findings, checks) = SiteHygieneParity.Native(read, "AppRelationships");

        foreach (var id in new[] { "SUP-02", "SUP-03", "SUP-04", "DEP-01", "DEP-02", "DEP-03", "DEP-04", "DEP-05", "REL-01" })
            Assert.Equal(HygieneCheckStates.Ran, checks.Single(c => c.CheckId == id).State);
        Assert.Equal(HygieneCheckStates.NotRun, checks.Single(c => c.CheckId == "SUP-01").State);
        var dep = Assert.Single(findings, f => f.CheckId == "DEP-01");
        Assert.Equal(HygieneSeverity.Info, dep.Severity);
        Assert.Contains("were not read", dep.Evidence);
        Assert.Contains(findings, f => f.CheckId == "REL-01");
        var edges = HygieneChecks.Inventory(read).Edges;
        Assert.Equal(RelationHealth.NotVisible, edges.Single(e => e.ToKey.StartsWith("CI_ID", StringComparison.Ordinal)).Health);
        Assert.DoesNotContain(HygieneSets.AccountScope, HygieneChecks.RelationSets);
        Assert.Contains(HygieneSets.AccountScope, HygieneChecks.RelationReadSets);
    }

    [Fact]
    public async Task ThePlanLeavesOutAFindingWhenTheAccountIsLimitedAtThePlan()
    {
        using var h = new SiteHygieneHarness(BrokenState());
        var finding = Sup01(await h.ScanAsync("AppRelationships"));
        Assert.Equal(HygieneFixKind.ClearBrokenSupersedence, finding.FixKind);
        h.Site.BeforeRun = (values, site) =>
        {
            if ((values["Operation"] as string) == "State") SetUsers(site.State, User("$me", Perm("SCOPE1", "Sales", "SMS0009R", "Application Administrator")));
        };

        var change = await SiteHygieneFixTests.PrepareAsync(h, HygieneFixKind.ClearBrokenSupersedence, finding);

        Assert.True(change.Blocked);
        Assert.Empty(change.Targets);
        var dropped = Assert.Single(change.Dropped);
        Assert.Contains("not proof that it was deleted", dropped.Message);
        Assert.Contains(LimitedText, dropped.Message);
        Assert.Empty(h.Site.Commands);
        Assert.Equal(["DTRule_1", "DTRule_2"], RuleIds(h.Site));
    }

    [Fact]
    public async Task TheWriteAsksForTheScopeAgainAndRefusesWhenItChangedAfterThePlan()
    {
        using var h = new SiteHygieneHarness(BrokenState());
        var finding = Sup01(await h.ScanAsync("AppRelationships"));
        var change = await SiteHygieneFixTests.PrepareAsync(h, HygieneFixKind.ClearBrokenSupersedence, finding);
        Assert.False(change.Blocked, string.Join(" ", change.Checks.Select(c => c.Message)));
        // The re-evaluation before the write still sees every application; only the script of the write sees the limit.
        h.Site.BeforeRun = (values, site) =>
        {
            if ((values["Operation"] as string) == "Apply") SetUsers(site.State, User("$me", Perm("SCOPE1", "Sales", "SMS0009R", "Application Administrator")));
        };

        var outcome = await SiteHygieneFixTests.ApplyAsync(h, change);

        var result = Assert.Single(outcome.Objects);
        Assert.Equal(HygieneResults.Skipped, result.Result);
        Assert.Contains("not proof that it was deleted", result.Message);
        Assert.Contains("Nothing was changed", result.Message);
        Assert.Empty(h.Site.Commands);
        Assert.Equal(["DTRule_1", "DTRule_2"], RuleIds(h.Site));
    }

    [Fact]
    public async Task AQueryOfTheReferencedApplicationThatFailsIsNotTakenAsADeletedApplication()
    {
        using var h = new SiteHygieneHarness(BrokenState());
        var finding = Sup01(await h.ScanAsync("AppRelationships"));
        var change = await SiteHygieneFixTests.PrepareAsync(h, HygieneFixKind.ClearBrokenSupersedence, finding);
        h.Site.BeforeRun = (values, site) =>
        {
            if ((values["Operation"] as string) == "Apply") site.Fail("cmd:Get-CMApplication");
        };

        var outcome = await SiteHygieneFixTests.ApplyAsync(h, change);

        var result = Assert.Single(outcome.Objects);
        Assert.Equal(HygieneResults.Failed, result.Result);
        Assert.Empty(h.Site.Commands);
        Assert.Equal(["DTRule_1", "DTRule_2"], RuleIds(h.Site));
    }

    [Fact]
    public async Task AFixThatTheAccountMayRunStillRemovesTheRuleAndReadsItBack()
    {
        using var h = new SiteHygieneHarness(BrokenState());
        var finding = Sup01(await h.ScanAsync("AppRelationships"));
        var change = await SiteHygieneFixTests.PrepareAsync(h, HygieneFixKind.ClearBrokenSupersedence, finding);
        var outcome = await SiteHygieneFixTests.ApplyAsync(h, change);
        Assert.Equal(HygieneResults.Done, Assert.Single(outcome.Objects).Result);
        Assert.Equal(["DTRule_2"], RuleIds(h.Site));
    }

    [Fact]
    public void AFailedRelationshipReadReportsEachCheckThatNeedsItAsNotRun()
    {
        var read = SiteHygieneParity.EmptySite();
        read.Tables[HygieneSets.Applications] = new HygieneTable(HygieneSets.Applications, []) { State = HygieneSetStates.Failed, Failure = "error" };
        var (findings, checks) = SiteHygieneParity.Native(read, "AppRelationships");
        string[] ids = ["SUP-01", "SUP-02", "SUP-03", "SUP-04", "DEP-01", "DEP-02", "DEP-03", "DEP-04", "DEP-05", "REL-01", "APP-07", "APP-08", "TSQ-05", "TSQ-06"];
        foreach (var id in ids)
        {
            var check = checks.Single(c => c.CheckId == id);
            Assert.True(check.State == HygieneCheckStates.NotRun, id + " is " + check.State);
            Assert.Contains("the read of applications failed", check.Reason);
        }
        Assert.DoesNotContain(findings, f => ids.Contains(f.CheckId));
    }

    [Fact]
    public async Task TheScanCountsTheChecksOfAFailedRelationshipReadAsDidNotRun()
    {
        using var h = new SiteHygieneHarness();
        h.Site.Fail("query:SMS_AppRelation_Flat");
        var result = await h.ScanAsync("AppRelationships");
        string[] ids = ["SUP-02", "SUP-03", "SUP-04", "DEP-01", "DEP-02", "DEP-03", "DEP-04", "DEP-05", "REL-01"];
        Assert.All(ids, id => Assert.Equal(HygieneCheckStates.NotRun, result.Checks.Single(c => c.CheckId == id).State));
        Assert.True(result.ChecksNotRun >= ids.Length);
        Assert.Contains("Reads that failed: application relations", result.Note);
    }

    private static HygieneSiteRead LoopAndChain()
    {
        string[] rel = ["FromApplicationCIID", "FromDeploymentTypeCIID", "ToApplicationCIID", "ToDeploymentTypeCIID", "RelationType"];
        string[] app = ["CI_ID", "ModelID", "ModelName", "LocalizedDisplayName", "IsEnabled", "IsExpired", "HasContent"];
        string[] Row(int ci, string name) => [ci.ToString(), (ci + 1000).ToString(), "ScopeId_X/Application_" + name, name, "True", "False", "True"];
        return SiteHygieneParity.EmptySite()
            .Put("Applications", app, Row(1, "A"), Row(2, "B"), Row(3, "C"), Row(4, "D"))
            .Put("AppRelations", rel, ["1", "11", "2", "21", "15"], ["2", "21", "1", "11", "15"], ["3", "31", "4", "41", "15"]);
    }

    [Fact]
    public void TheTreeListsALoopAndAChainThatTheLoopDoesNotReach()
    {
        var inventory = HygieneChecks.Inventory(LoopAndChain());
        var roots = HygieneRelationTree.Roots(inventory, RelationKinds.Supersedes).Select(k => inventory.Apps[k].Name).ToList();
        Assert.Equal(["C", "A"], roots);
    }

    [Fact]
    public void TheRelationshipPageTreeListsTheSameRoots()
    {
        var inventory = HygieneChecks.Inventory(LoopAndChain());
        var roots = new RelationGraph(inventory.Edges.Where(e => e.Kind == RelationKinds.Supersedes)).Roots().Select(k => inventory.Apps[k].Name).ToList();
        Assert.Equal(["C", "A"], roots);
    }
}
