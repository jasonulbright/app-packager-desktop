using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services.Wsus;

namespace ApplicationPackagerEngine.Tests.Wsus;

/// <summary>The life of a published update that needs no server: expiry choice, revision check, deadline text, CSV export, and the client calls around them.</summary>
[Trait("Tier", "Full")]
public class WsusLifecycleTests
{
    private static readonly WsusSettings Settings = new() { ServerName = "wsus01.contoso.com" };

    private static WsusPublishedUpdate Row(string title, bool superseded = false, bool expired = false, int revision = 1, string approvalText = "", string groups = "") =>
        new(Guid.NewGuid().ToString(), title, "Update", "AppPackager:catalog:tool/default", "1.0", null, "2026-12-01 10:00", groups, false, superseded, expired, revision, approvalText);

    [Fact]
    public void ExpireSupersededTakesOnlyTheSupersededRowsThatAreNotExpired()
    {
        var rows = new[] { Row("Current"), Row("Old", superseded: true), Row("Gone", superseded: true, expired: true), Row("Expired only", expired: true) };

        Assert.Equal(["Old"], WsusLifecycle.SupersededToExpire(rows).Select(r => r.Title));
        Assert.Empty(WsusLifecycle.SupersededToExpire([]));
    }

    [Fact]
    public void ANewBuildIdWithTheSameTitleAndTextIsNoRevision()
    {
        var existing = new WsusUpdateCandidate("id", "Contoso Tool 1.0", "Contoso Tool 1.0, published by AppPackager from build 20261201-1.\r\n\r\nAppPackager identity: x\r\nAppPackager plan: 0123456789abcdef", null, false, "Published");

        Assert.False(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Contoso Tool 1.0, published by AppPackager from build 20261219-7.\r\n\r\nAppPackager identity: x\r\nAppPackager plan: 0123456789abcdef"));
        Assert.False(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Contoso Tool 1.0, published by AppPackager.\r\n\r\nAppPackager identity: x\r\nAppPackager plan: 0123456789abcdef"));
        Assert.True(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Contoso Tool 1.1, published by AppPackager from build 20261219-7.\r\n\r\nAppPackager identity: x\r\nAppPackager plan: 0123456789abcdef"));
    }

    [Fact]
    public void ARevisionIsNeededWhenOnlyTheTitleOrTheDescriptionDiffers()
    {
        var existing = new WsusUpdateCandidate("id", "Contoso Tool 1.0", "Text\r\nAppPackager plan: 0123456789abcdef", null, false, "Published");

        Assert.False(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Text\r\nAppPackager plan: 0123456789abcdef"));
        Assert.False(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Text\nAppPackager plan: 0123456789abcdef\r\n"));
        Assert.True(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0 (x64)", "Text\r\nAppPackager plan: 0123456789abcdef"));
        Assert.True(WsusLifecycle.NeedsRevision(existing, "contoso tool 1.0", "Text\r\nAppPackager plan: 0123456789abcdef"));
        Assert.True(WsusLifecycle.NeedsRevision(existing, "Contoso Tool 1.0", "Other text\r\nAppPackager plan: 0123456789abcdef"));
    }

    [Fact]
    public void ARevisedDescriptionKeepsTheIdentityLineAndThePlanLineAndDropsThoseLinesOfTheNewText()
    {
        var current = "Old text\r\n\r\nAppPackager identity: AppPackager:catalog:tool/default; type Update; version 1.0\r\nAppPackager plan: 0123456789abcdef";

        var revised = WsusLifecycle.ReviseDescription(current, "New text\r\nAppPackager plan: ffffffffffffffff\r\n\r\n");

        Assert.Equal("New text\r\n\r\nAppPackager identity: AppPackager:catalog:tool/default; type Update; version 1.0\r\nAppPackager plan: 0123456789abcdef", revised);
    }

    [Theory]
    [InlineData("2026-12-31 18:00", "2026-12-31T18:00:00.0000000+00:00")]
    [InlineData("2026-12-31T18:00:00Z", "2026-12-31T18:00:00.0000000+00:00")]
    [InlineData("2026-12-31T20:00:00+02:00", "2026-12-31T18:00:00.0000000+00:00")]
    [InlineData("  2026-12-31  ", "2026-12-31T00:00:00.0000000+00:00")]
    public void ReadsADeadlineWithNoZoneAsUtcAndConvertsAZonedTimeToUtc(string text, string expected)
    {
        Assert.True(WsusLifecycle.TryParseDeadline(text, out var deadline, out var error), error);

        Assert.Equal(DateTimeOffset.Parse(expected), deadline);
        Assert.Equal(TimeSpan.Zero, deadline!.Value.Offset);
        Assert.Equal("", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NoDeadlineTextMeansNoDeadline(string? text)
    {
        Assert.True(WsusLifecycle.TryParseDeadline(text, out var deadline, out var error));

        Assert.Null(deadline);
        Assert.Equal("", error);
    }

    [Fact]
    public void RefusesADeadlineThatIsNotADateAndGivesAnExample()
    {
        Assert.False(WsusLifecycle.TryParseDeadline("tomorrow", out var deadline, out var error));

        Assert.Null(deadline);
        Assert.Equal("The deadline 'tomorrow' is not a date and time. Use UTC, for example 2026-12-31 18:00.", error);
    }

    [Fact]
    public void TheCsvHasTheGridColumnsAndOneLinePerUpdateWithCrLfLineEnds()
    {
        var csv = WsusLifecycle.ToCsv([Row("Tool", revision: 3, approvalText: "All Computers (deadline 2026-12-31 18:00 UTC)", groups: "All Computers")]);

        var lines = csv.Split("\r\n");
        Assert.Equal("Title,Type,Version,Revision,Created,Approved For,Declined,Superseded,Expired,Package ID,Identity", lines[0]);
        Assert.StartsWith("Tool,Update,1.0,3,2026-12-01 10:00,All Computers (deadline 2026-12-31 18:00 UTC),False,False,False,", lines[1]);
        Assert.EndsWith(",AppPackager:catalog:tool/default", lines[1]);
        Assert.Equal("", lines[2]);
        Assert.Equal(3, lines.Length);
    }

    [Fact]
    public void TheCsvQuotesCommasQuotesAndLineBreaksAndNeutralizesFormulas()
    {
        var csv = WsusLifecycle.ToCsv([Row("A, \"B\"\nC"), Row("=HYPERLINK(\"x\")"), Row("+1"), Row("-1"), Row("@SUM(A1)")]);

        Assert.Contains("\"A, \"\"B\"\"\nC\",Update", csv);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\",Update", csv);
        Assert.Contains("'+1,Update", csv);
        Assert.Contains("'-1,Update", csv);
        Assert.Contains("'@SUM(A1),Update", csv);
    }

    [Fact]
    public void TheCsvOfNoUpdatesHoldsTheHeaderOnly()
    {
        Assert.Equal(string.Join(",", WsusLifecycle.CsvColumns) + "\r\n", WsusLifecycle.ToCsv([]));
    }

    [Fact]
    public void TheApprovedForColumnShowsTheApprovalTextAndFallsBackToTheInstallGroups()
    {
        Assert.Equal("Pilot (remove, deadline 2026-12-31 18:00 UTC)", Row("T", approvalText: "Pilot (remove, deadline 2026-12-31 18:00 UTC)", groups: "x").ApprovedFor);
        Assert.Equal("Pilot", Row("T", groups: "Pilot").ApprovedFor);
    }

    private static JsonObject UpdateRow(string title, string text, int revision) => new()
    {
        ["PackageId"] = Guid.NewGuid().ToString(), ["Title"] = title, ["Created"] = "2026-09-20T00:00:00.0000000Z",
        ["Description"] = WsusIdentity.IdentityLine("AppPackager:catalog:tool/default", "Update"),
        ["ApprovedGroups"] = new JsonArray("Pilot"), ["ApprovalsRead"] = true, ["Revision"] = revision, ["ApprovedFor"] = text,
        ["Declined"] = false, ["Superseded"] = false, ["PublicationState"] = "Published"
    };

    [Fact]
    public void ReadsTheRevisionAndTheApprovalTextOfAListedUpdate()
    {
        var rows = WsusAdminClient.ReadPublishedUpdates(new JsonArray(UpdateRow("Tool", "Pilot (deadline 2026-12-31 18:00 UTC)", 4)), false);

        Assert.Equal(4, rows.Single().Revision);
        Assert.Equal("Pilot (deadline 2026-12-31 18:00 UTC)", rows.Single().ApprovedFor);
    }

    [Fact]
    public void ShowsNoApprovalTextWhenTheApprovalsCouldNotBeRead()
    {
        var row = UpdateRow("Tool", "Pilot", 1);
        row["ApprovalsRead"] = false;

        Assert.Equal("unknown", WsusAdminClient.ReadPublishedUpdates(new JsonArray(row), false).Single().ApprovedFor);
    }

    [Fact]
    public async Task SendsTheDeadlineAsUtcTextAndTheRemovalActionToTheAdapter()
    {
        var runner = new FakeAdapterRunner((_, _, _) => FakeAdapterRunner.Ok(new JsonObject { ["Results"] = new JsonArray() }));
        var deadline = new DateTimeOffset(2026, 12, 31, 20, 0, 0, TimeSpan.FromHours(2));

        await new WsusAdminClient(runner).SetStateAsync(Settings, [Guid.NewGuid()], WsusUpdateActions.ApproveRemoval, "Pilot", deadline);

        var call = Assert.Single(runner.Calls);
        Assert.Equal("SetState", call.Operation);
        Assert.Equal("ApproveRemoval", call.Request["Action"]!.GetValue<string>());
        Assert.Equal("2026-12-31T18:00:00.0000000Z", call.Request["DeadlineUtc"]!.GetValue<string>());
    }

    [Fact]
    public async Task SendsNoDeadlineTextWhenThereIsNone()
    {
        var runner = new FakeAdapterRunner((_, _, _) => FakeAdapterRunner.Ok(new JsonObject { ["Results"] = new JsonArray() }));

        await new WsusAdminClient(runner).SetStateAsync(Settings, [Guid.NewGuid()], WsusUpdateActions.Approve, "Pilot");

        Assert.Equal("", runner.Calls[0].Request["DeadlineUtc"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(WsusUpdateActions.Decline)]
    [InlineData(WsusUpdateActions.Expire)]
    [InlineData(WsusUpdateActions.Remove)]
    public async Task RefusesADeadlineOnAnActionThatIsNotAnApprovalBeforeAnyServerCall(string action)
    {
        var runner = new FakeAdapterRunner((_, _, _) => throw new InvalidOperationException("no call expected"));

        var ex = await Assert.ThrowsAsync<WsusOperationException>(() =>
            new WsusAdminClient(runner).SetStateAsync(Settings, [Guid.NewGuid()], action, null, DateTimeOffset.UtcNow));

        Assert.Equal(WsusErrorKinds.Input, ex.Kind);
        Assert.Equal("Only an approval takes a deadline.", ex.Message);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task ApproveRemovalNeedsAComputerGroup()
    {
        var runner = new FakeAdapterRunner((_, _, _) => throw new InvalidOperationException("no call expected"));

        var ex = await Assert.ThrowsAsync<WsusOperationException>(() =>
            new WsusAdminClient(runner).SetStateAsync(Settings, [Guid.NewGuid()], WsusUpdateActions.ApproveRemoval));

        Assert.Contains("needs a computer group", ex.Message);
    }

    [Fact]
    public void OnlyTheTwoApprovalActionsAreApprovals()
    {
        Assert.Equal([WsusUpdateActions.Approve, WsusUpdateActions.ApproveRemoval], WsusUpdateActions.All.Where(WsusUpdateActions.IsApproval));
    }

    [Fact]
    public void ExplainsAnApprovalForRemovalThatWsusRefusesBecauseTheUpdateHasNoUninstall()
    {
        var results = WsusAdminClient.ReadStateResults(new JsonArray(new JsonObject
        {
            ["PackageId"] = Guid.NewGuid().ToString(), ["Title"] = "Tool", ["Found"] = true, ["Ok"] = false,
            ["Message"] = "Can not create an uninstall deployment to an update that does not support uninstall"
        }), WsusUpdateActions.ApproveRemoval);

        Assert.EndsWith("remove that software with ConfigMgr, Intune or a script.", results[0].Message);
    }

    private static JsonObject CleanupData(bool cleanupOk = true, bool foldersRead = true, params JsonObject[] folders) => new()
    {
        ["ServerName"] = "wsus01",
        ["Cleanup"] = new JsonObject { ["Ok"] = cleanupOk, ["Message"] = cleanupOk ? "" : "busy", ["DiskSpaceFreed"] = 5 * 1024 * 1024, ["ExpiredUpdatesDeclined"] = 2 },
        ["FoldersRead"] = foldersRead, ["FoldersError"] = foldersRead ? "" : "denied", ["Folders"] = new JsonArray(folders.Select(f => (JsonNode)f).ToArray())
    };

    private static JsonObject Folder(string name, bool deleted, bool skipped = false, string message = "") =>
        new() { ["Name"] = name, ["Deleted"] = deleted, ["Skipped"] = skipped, ["Message"] = message };

    [Fact]
    public async Task CleanUpServerSendsTheMinimumAgeAndReadsBothSteps()
    {
        var runner = new FakeAdapterRunner((_, _, _) => FakeAdapterRunner.Ok(CleanupData(true, true, Folder("a", true), Folder("b", false, skipped: true), Folder("c", false, message: "in use"))));
        var progress = new List<string>();

        var result = await new WsusAdminClient(runner).CleanUpServerAsync(Settings, 30, progress.Add);

        Assert.Equal("Cleanup", runner.Calls[0].Operation);
        Assert.Equal(30, runner.Calls[0].Request["MinimumAgeMinutes"]!.GetValue<int>());
        Assert.Equal(30, result.MinimumAgeMinutes);
        Assert.Contains("left alone because they changed in the last 30 minutes", progress[0]);
        Assert.True(result.CleanupOk);
        Assert.Equal(5 * 1024 * 1024, result.DiskSpaceFreed);
        Assert.Equal(2, result.ExpiredUpdatesDeclined);
        Assert.Equal((1, 1, 1), (result.FoldersDeleted, result.FoldersSkipped, result.FoldersFailed));
        Assert.False(result.Ok);
        Assert.Single(progress);
        Assert.Contains("WSUS cleanup done: 2 expired update(s) declined, 5 MB freed", progress[0]);
    }

    [Fact]
    public async Task CleanUpServerUsesTheDefaultMinimumAge()
    {
        var runner = new FakeAdapterRunner((_, _, _) => FakeAdapterRunner.Ok(CleanupData()));

        var result = await new WsusAdminClient(runner).CleanUpServerAsync(Settings);

        Assert.Equal(WsusAdminClient.DefaultCleanupMinimumAgeMinutes, runner.Calls[0].Request["MinimumAgeMinutes"]!.GetValue<int>());
        Assert.True(result.Ok);
    }

    [Fact]
    public void ACleanupWithNoFolderReadOrAFailedStepIsNotOk()
    {
        Assert.False(WsusAdminClient.ReadCleanup(CleanupData(foldersRead: false)).Ok);
        Assert.False(WsusAdminClient.ReadCleanup(CleanupData(cleanupOk: false)).Ok);
        Assert.True(WsusAdminClient.ReadCleanup(CleanupData(folders: Folder("a", true))).Ok);
    }

    [Fact]
    public void TheCleanupSummaryNamesEachStepAndEachFolderThatStayed()
    {
        var summary = WsusMessages.CleanupSummary(WsusAdminClient.ReadCleanup(
            CleanupData(true, true, Folder("a", true), Folder("b", false, skipped: true), Folder("c", false, message: "in use"))));

        Assert.Equal("WSUS cleanup done: 2 expired update(s) declined, 5 MB freed; package folders without an update: 1 deleted, "
            + $"1 left alone because they changed in the last {WsusAdminClient.DefaultCleanupMinimumAgeMinutes} minutes, 1 not deleted (c: in use).", summary);
    }

    [Fact]
    public void TheCleanupSummaryNamesAFailedCleanupAndFoldersThatWereNotChecked()
    {
        var summary = WsusMessages.CleanupSummary(WsusAdminClient.ReadCleanup(CleanupData(cleanupOk: false, foldersRead: false)));

        Assert.Equal("WSUS cleanup failed: busy; package folders not checked: denied.", summary);
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
    public void FormatsByteCounts(long bytes, string expected)
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { Assert.Equal(expected, WsusMessages.FormatBytes(bytes)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void TheSummaryNamesTheMinimumAgeThatTheCleanupApplied()
    {
        var folders = new[] { new WsusCleanupFolder("a", false, true, "") };
        var result = new WsusCleanupResult("wsus01", true, "", 0, 0, true, "", folders) { MinimumAgeMinutes = 30 };

        Assert.Contains("changed in the last 30 minutes", WsusMessages.CleanupSummary(result));
    }

    [Fact]
    public void TheFolderMessageNamesTheLaterCleanup()
    {
        Assert.Equal("The update is removed; its package folder on the server was not deleted: Access is denied Clean Up Server deletes the folder later.",
            WsusMessages.PackageFolderNotDeleted("Access is denied"));
    }

    [Fact]
    public async Task ReviseSendsTheIdTheTrimmedTitleAndTheDescriptionAndReadsTheRevisions()
    {
        var id = Guid.NewGuid();
        var runner = new FakeAdapterRunner((_, _, _) => FakeAdapterRunner.Ok(new JsonObject
        {
            ["PackageId"] = id.ToString(), ["Title"] = "New", ["Found"] = true, ["Ok"] = true, ["Message"] = "", ["OldRevision"] = 2, ["NewRevision"] = 3
        }));
        var progress = new List<string>();

        var result = await new WsusAdminClient(runner).ReviseAsync(Settings, id, "  New  ", "Text", progress.Add);

        Assert.Equal("Revise", runner.Calls[0].Operation);
        Assert.Equal("New", runner.Calls[0].Request["Title"]!.GetValue<string>());
        Assert.Equal("Text", runner.Calls[0].Request["Description"]!.GetValue<string>());
        Assert.Equal(id.ToString(), runner.Calls[0].Request["PackageId"]!.GetValue<string>());
        Assert.True(result.Ok);
        Assert.Equal((2, 3), (result.OldRevision, result.NewRevision));
        Assert.Contains("revision 2 to 3", Assert.Single(progress));
    }

    [Fact]
    public async Task ReviseRefusesAnEmptyTitleBeforeAnyServerCall()
    {
        var runner = new FakeAdapterRunner((_, _, _) => throw new InvalidOperationException("no call expected"));

        var ex = await Assert.ThrowsAsync<WsusOperationException>(() => new WsusAdminClient(runner).ReviseAsync(Settings, Guid.NewGuid(), " ", "Text"));

        Assert.Equal("The title cannot be empty.", ex.Message);
    }

    [Fact]
    public void ReadsAFailedAndAMissingRevision()
    {
        var failed = WsusAdminClient.ReadRevision(new JsonObject
        {
            ["PackageId"] = "id", ["Title"] = "T", ["Found"] = true, ["Ok"] = false, ["Message"] = "Verification of file signature failed for file: x.cab", ["OldRevision"] = 1, ["NewRevision"] = 1
        });
        var missing = WsusAdminClient.ReadRevision(new JsonObject { ["PackageId"] = "id2", ["Found"] = false, ["Ok"] = false });

        Assert.False(failed.Ok);
        Assert.StartsWith("WSUS did not revise the update: Verification of file signature failed", failed.Message);
        Assert.Contains("signing certificate", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(missing.Ok);
        Assert.Equal("WSUS has no update with id id2.", missing.Message);
    }
}
