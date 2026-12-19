using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Wsus;

namespace ApplicationPackagerEngine.Tests.Wsus;

/// <summary>
/// The shipped adapter script under Windows PowerShell 5.1: it parses, it
/// takes every value from its request file, it refuses on a computer without
/// the WSUS console with the console install text, and its operations produce
/// the result shape the client reads when a stand-in replaces the server.
/// </summary>
public class WsusAdapterScriptTests : IDisposable
{
    private const string ApiMissing = "The WSUS administration API is not installed on this computer. Install the WSUS console: on Windows 10 or 11, Settings > System > Optional features > RSAT: Windows Server Update Services Tools (Add-WindowsCapability -Online -Name Rsat.WSUS.Tools~~~~0.0.1.0); on Windows Server, Install-WindowsFeature UpdateServices-UI.";

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static bool WsusApiInstalled() =>
        File.Exists(Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"Update Services\Api\Microsoft.UpdateServices.Administration.dll"))
        || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\assembly\GAC_MSIL\Microsoft.UpdateServices.Administration"));

    [Fact]
    public async Task ParsesUnderTheWindowsPowerShell51ParserWithoutErrors()
    {
        var adapter = Path.Combine(_temp.Path, "WsusAdapter.ps1");
        File.WriteAllText(adapter, WsusAdapterRunner.ScriptText(), new UTF8Encoding(true));
        const string script = """
            param([string]$Path)
            $tokens = $null; $errors = $null
            [void][System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
            Write-Output ('PSVersion ' + $PSVersionTable.PSVersion.Major + '.' + $PSVersionTable.PSVersion.Minor)
            Write-Output ('Errors ' + @($errors).Count)
            foreach ($e in @($errors)) { Write-Output ($e.Extent.StartLineNumber.ToString() + ': ' + $e.Message) }
            """;
        var run = await WindowsPowerShellHost.RunAsync(script, null, default, "ap-wsus-test", ["-Path", adapter]);
        Assert.Equal(0, run.ExitCode);
        Assert.Contains("PSVersion 5.1", run.StdOut);
        Assert.Contains("Errors 0", run.StdOut);
    }

    [Fact]
    public void CarriesNoStringBuiltCommandsAndReadsEveryValueFromItsRequest()
    {
        var text = WsusAdapterRunner.ScriptText();
        Assert.DoesNotContain("Invoke-Expression", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"(?i)\biex\b", text);
        Assert.DoesNotMatch(@"(?i)\[scriptblock\]::Create|NewScriptBlock|Invoke-Command|Add-Type|Start-Process|\.InvokeScript\(", text);
        Assert.DoesNotMatch(@"&\s*\$", text);
        // The only parameter is the request path; every other value is a property of the request.
        Assert.Matches(@"(?m)^param\(\[string\]\$InputPath = ''\)\r?$", text);
        Assert.Single(Regex.Matches(text, @"(?m)^param\("));
        Assert.Contains("[System.IO.File]::ReadAllText($InputPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json", text);
    }

    [Fact]
    public async Task RefusesOnAComputerWithoutTheWsusConsoleWithTheConsoleInstallText()
    {
        var runner = new WsusAdapterRunner();
        if (WsusApiInstalled())
        {
            Assert.True((await new WsusAdminClient(runner).GetStatusAsync(new WsusSettings { ServerName = "wsus01.contoso.com" })).Api.Available);
            return;
        }
        var groups = await runner.RunAsync("Groups", WsusAdminClient.Request(new WsusSettings { ServerName = "wsus01.contoso.com" }.Normalize()));
        Assert.False(groups.Ok);
        Assert.Equal(WsusErrorKinds.ApiMissing, groups.ErrorKind);
        Assert.Equal(ApiMissing, groups.Error);

        var status = await new WsusAdminClient(runner).GetStatusAsync(new WsusSettings { ServerName = "wsus01.contoso.com" });
        Assert.False(status.Connected);
        Assert.False(status.Api.Available);
        Assert.Equal(ApiMissing, status.Api.Reason);
        Assert.Equal(ApiMissing, status.Message);
    }

    [Fact]
    public async Task RefusesARequestWithoutAServerAndAnUnknownOperation()
    {
        var runner = new WsusAdapterRunner();
        var noServer = await runner.RunAsync("Groups", new JsonObject { ["Settings"] = new JsonObject { ["ServerName"] = "" } });
        Assert.Equal(WsusErrorKinds.Input, noServer.ErrorKind);
        Assert.Equal("No WSUS server is configured.", noServer.Error);
        var unknown = await runner.RunAsync("Format-Disk", new JsonObject());
        Assert.Equal(WsusErrorKinds.Input, unknown.ErrorKind);
        Assert.Equal("Operation 'Format-Disk' is not known.", unknown.Error);
    }

    [Fact]
    public async Task TakesAServerNameWithQuotesAndSemicolonsAsDataOnly()
    {
        var marker = Path.Combine(_temp.Path, "injected.txt");
        var hostile = $"x'; Set-Content -Path '{marker}' -Value 1; '\"; $(Set-Content -Path '{marker}' -Value 2)";
        JsonObject Hostile() => new() { ["Settings"] = new JsonObject { ["ServerName"] = hostile, ["PortNumber"] = 8530, ["UseSsl"] = false } };
        var (result, _) = await StandIn("Default", "Groups", Hostile());
        Assert.True(result.Ok, result.Error);
        var (refused, _) = await StandIn("Reporter", "SetState",
            AddTo(Hostile(), "Action", "Decline", "PackageIds", new JsonArray("bbbbbbbb-0000-0000-0000-000000000002")));
        Assert.EndsWith($"on WSUS {hostile}. Add it to the WSUS Administrators group on the server.", refused.Error);
        Assert.False(File.Exists(marker));
    }

    private async Task<(WsusAdapterResult Result, IReadOnlyList<string> Log)> StandIn(string scenario, string operation, JsonObject request, string? stdin = null)
    {
        var adapter = Path.Combine(_temp.Path, "WsusAdapter.ps1");
        File.WriteAllText(adapter, WsusAdapterRunner.ScriptText(), new UTF8Encoding(true));
        var requestPath = Path.Combine(_temp.Path, $"request-{Guid.NewGuid():N}.json");
        var resultPath = Path.Combine(_temp.Path, $"result-{Guid.NewGuid():N}.json");
        var document = (JsonObject)request.DeepClone();
        document["Operation"] = operation;
        document["ResultPath"] = resultPath;
        File.WriteAllText(requestPath, document.ToJsonString(), new UTF8Encoding(false));
        var harness = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WsusAdapter", "Invoke-AdapterWithStandIns.ps1"));
        var run = await WindowsPowerShellHost.RunAsync(harness, null, default, "ap-wsus-test",
            ["-AdapterPath", adapter, "-RequestPath", requestPath, "-Scenario", scenario], stdin ?? "");
        var result = WsusAdapterRunner.ReadResult(resultPath, run.ExitCode, run.StdErr);
        var log = File.Exists(resultPath)
            ? WsusAdminClient.Strings(JsonNode.Parse(File.ReadAllText(resultPath))!["StandInLog"])
            : [];
        return (result, log);
    }

    private static JsonObject Request(string server = "wsus01.contoso.com") =>
        WsusAdminClient.Request(new WsusSettings { ServerName = server }.Normalize());

    [Fact]
    public async Task ReturnsGroupNamesSortedOnceEachAsAnArrayEvenForOneGroup()
    {
        var (many, _) = await StandIn("Default", "Groups", Request());
        Assert.True(many.Ok);
        Assert.Equal(["All Computers", "Pilot"], WsusAdminClient.Strings(many.Data!["Names"]));
        var (one, _) = await StandIn("OneGroup", "Groups", Request());
        Assert.IsType<JsonArray>(one.Data!["Names"]);
        Assert.Equal(["Pilot"], WsusAdminClient.Strings(one.Data["Names"]));
    }

    [Fact]
    public async Task ReadsThePfxPasswordFromStandardInputAndRefusesAnInsecureConnection()
    {
        var pfx = Path.Combine(_temp.Path, "signing.pfx");
        File.WriteAllText(pfx, "stand-in");
        var request = Request();
        request["PfxPath"] = pfx;
        var (result, log) = await StandIn("Default", "ImportPfx", request, "pa'ss; word");
        Assert.True(result.Ok, result.Error);
        Assert.Equal([$"pfx {pfx} password pa'ss; word", "save"], log);

        var (insecure, insecureLog) = await StandIn("Insecure", "ImportPfx", request, "pa'ss; word");
        Assert.Equal(WsusErrorKinds.InsecureConnection, insecure.ErrorKind);
        Assert.StartsWith("Importing a PFX sends its private key and password to the server inside the API call, and this connection is not secure.", insecure.Error);
        Assert.Empty(insecureLog);
    }

    [Fact]
    public async Task APfxPasswordWithNonAsciiCharactersArrivesUnchanged()
    {
        var pfx = Path.Combine(_temp.Path, "signing.pfx");
        File.WriteAllText(pfx, "stand-in");
        var request = Request();
        request["PfxPath"] = pfx;
        const string password = "päß wörd €é中";

        var (result, log) = await StandIn("Default", "ImportPfx", request, password);

        Assert.True(result.Ok, result.Error);
        Assert.Equal([$"pfx {pfx} password {password}", "save"], log);
    }

    [Fact]
    public async Task NamesTheAccountRoleWhenTheAccountIsNotAWsusAdministrator()
    {
        var (result, _) = await StandIn("Reporter", "SetState", AddTo(Request(), "Action", "Decline", "PackageIds", new JsonArray("bbbbbbbb-0000-0000-0000-000000000002")));
        Assert.Equal(WsusErrorKinds.NotAdministrator, result.ErrorKind);
        Assert.Matches(@"^The account .*\\.* has the role Reporter on WSUS wsus01\.contoso\.com\. Add it to the WSUS Administrators group on the server\.$", result.Error);
    }

    [Fact]
    public async Task ReportsAConnectionFailureByKindSoTheClientAddsTheHint()
    {
        var (result, _) = await StandIn("ConnectFails", "Groups", Request());
        Assert.Equal(WsusErrorKinds.Connect, result.ErrorKind);
        Assert.Equal("The request failed with HTTP status 404: Not Found.", result.Error);
        Assert.Equal("Connecting to WSUS wsus01.contoso.com:8530 failed: The request failed with HTTP status 404: Not Found. " + WsusMessages.ConsoleVersionHint,
            WsusMessages.Compose(result, new WsusSettings { ServerName = "wsus01.contoso.com" }.Normalize()));
    }

    [Fact]
    public async Task RemovesEachUpdateOnItsOwnDecliningBeforeDeleting()
    {
        var request = AddTo(Request(), "Action", "Remove", "PackageIds", new JsonArray(
            "bbbbbbbb-0000-0000-0000-000000000001", "bbbbbbbb-0000-0000-0000-000000000002",
            "bbbbbbbb-0000-0000-0000-000000000003", "bbbbbbbb-0000-0000-0000-000000000004"));
        var (result, log) = await StandIn("Default", "SetState", request);
        Assert.True(result.Ok, result.Error);
        Assert.Equal(["delete bbbbbbbb-0000-0000-0000-000000000001", "decline Tool 2", "delete bbbbbbbb-0000-0000-0000-000000000002", "decline Tool 4"], log);
        var rows = WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.Remove);
        Assert.Equal(4, rows.Count);
        Assert.True(rows[0].Ok);
        Assert.Contains("package folder on the server was not deleted: Access is denied", rows[0].Message);
        Assert.Contains("no update with id", rows[2].Message);
        Assert.False(rows[3].Ok);
        Assert.Matches("still referenced.*Expire this update instead.*The update is now declined\\.$", rows[3].Message);
    }

    [Fact]
    public async Task ALookupFailureRetainsEarlierStateResultsAndProcessesLaterUpdates()
    {
        var request = AddTo(Request(), "Action", "Decline", "PackageIds", new JsonArray(
            "bbbbbbbb-0000-0000-0000-000000000001", "bbbbbbbb-0000-0000-0000-000000000002",
            "bbbbbbbb-0000-0000-0000-000000000004"));

        var (result, log) = await StandIn("LookupFails", "SetState", request);

        Assert.True(result.Ok, result.Error);
        var rows = WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.Decline);
        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].Ok);
        Assert.False(rows[1].Ok);
        Assert.Contains("Update lookup timed out", rows[1].Message);
        Assert.True(rows[2].Ok);
        Assert.Equal(["decline Tool 1", "decline Tool 4"], log);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Pilot")]
    public async Task ALookupFailureAfterPublishDoesNotLoseTheSuccessfulPublication(string approvalGroup)
    {
        var request = PublishRequest("staged bytes", Sha256Hex("staged bytes"));
        request["Plan"]!["PackageId"] = "bbbbbbbb-0000-0000-0000-000000000002";
        request["ApprovalGroup"] = approvalGroup;
        request["DeclinePackageIds"] = new JsonArray("bbbbbbbb-0000-0000-0000-000000000004");

        var (result, log) = await StandIn("LookupFails", "Publish", request);

        Assert.True(result.Ok, result.Error);
        Assert.True(WsusAdminClient.Bool(result.Data, "Published"));
        Assert.False(WsusAdminClient.Bool(result.Data, "UpdateVisible"));
        Assert.Equal("Update lookup timed out", WsusAdminClient.Str(result.Data, "UpdateVisibilityError"));
        Assert.Contains("publish", log);
        // Earlier versions are declined only after the replacement is approved.
        Assert.Equal(approvalGroup.Length == 0, log.Contains("decline Tool 4"));
        Assert.Equal(approvalGroup.Length > 0, WsusAdminClient.Bool(result.Data, "DeclinesSkipped"));
        if (approvalGroup.Length > 0)
        {
            Assert.False(WsusAdminClient.Bool(result.Data!["Approval"]!.AsObject(), "Ok"));
            Assert.Contains("Update lookup timed out", WsusAdminClient.Str(result.Data["Approval"]!.AsObject(), "Message"));
        }
    }

    [Fact]
    public async Task KeepsTheEarlierVersionsWhenTheApprovalOfAnExistingUpdateFails()
    {
        var request = Request();
        request["ExistingPackageId"] = "bbbbbbbb-0000-0000-0000-000000000002";
        request["ApprovalGroup"] = "Pilto";
        request["DeclinePackageIds"] = new JsonArray("bbbbbbbb-0000-0000-0000-000000000004");
        var (result, log) = await StandIn("Default", "Publish", request);
        Assert.True(result.Ok, result.Error);
        Assert.False(WsusAdminClient.Bool(result.Data, "Published"));
        Assert.True(WsusAdminClient.Bool(result.Data, "UpdateVisible"));
        var approval = result.Data!["Approval"]!.AsObject();
        Assert.False(WsusAdminClient.Bool(approval, "Ok"));
        Assert.Equal("WSUS has no computer group named 'Pilto'.", WsusAdminClient.Str(approval, "Message"));
        Assert.Empty(result.Data["Declines"]!.AsArray());
        Assert.True(WsusAdminClient.Bool(result.Data, "DeclinesSkipped"));
        Assert.Empty(log);
    }

    [Fact]
    public async Task DeclinesTheEarlierVersionsOnceTheApprovalOfAnExistingUpdateSucceeds()
    {
        var request = Request();
        request["ExistingPackageId"] = "bbbbbbbb-0000-0000-0000-000000000002";
        request["ApprovalGroup"] = "Pilot";
        request["DeclinePackageIds"] = new JsonArray("bbbbbbbb-0000-0000-0000-000000000004");
        var (result, log) = await StandIn("Default", "Publish", request);
        Assert.True(result.Ok, result.Error);
        Assert.True(WsusAdminClient.Bool(result.Data!["Approval"]!.AsObject(), "Ok"), WsusAdminClient.Str(result.Data["Approval"]!.AsObject(), "Message"));
        var decline = Assert.Single(result.Data["Declines"]!.AsArray())!.AsObject();
        Assert.True(WsusAdminClient.Bool(decline, "Ok"));
        Assert.False(WsusAdminClient.Bool(result.Data, "DeclinesSkipped"));
        Assert.Contains("decline Tool 4", log);
    }

    [Fact]
    public async Task ListsUpdatesAsAnArrayWithTheDescriptionTheClientParses()
    {
        var (result, _) = await StandIn("Default", "List", Request());
        Assert.True(result.Ok, result.Error);
        Assert.IsType<JsonArray>(result.Data!["Rows"]);
        var rows = WsusAdminClient.ReadPublishedUpdates(result.Data["Rows"] as JsonArray, false);
        var row = Assert.Single(rows);
        Assert.Equal("AppPackager:catalog:package-tool/default", row.IdentityTag);
        Assert.Equal("2", row.Version);
        Assert.NotNull(row.Created);
    }

    [Fact]
    public async Task ImportsCatalogUpdatesOneByOne()
    {
        var request = Request();
        request["UpdateIds"] = new JsonArray("12345678-90ab-cdef-1234-567890abcdef", "00000000-0000-0000-0000-00000000dead");
        var (result, _) = await StandIn("Default", "CatalogImport", request);
        var rows = result.Data!["Results"]!.AsArray().Select(n => n!.AsObject()).ToList();
        Assert.True(WsusAdminClient.Bool(rows[0], "Ok"));
        Assert.Equal("Update not found in the catalog", WsusAdminClient.Str(rows[1], "Message"));
    }

    [Fact]
    public async Task RefusesAPayloadPathOutsideTheContentFolderBeforeBuildingAPackage()
    {
        var request = Request();
        request["ContentFolder"] = _temp.Path;
        request["PayloadFiles"] = new JsonArray(@"..\outside.txt");
        request["Plan"] = new JsonObject { ["PackageId"] = Guid.NewGuid().ToString() };
        var (result, _) = await StandIn("Default", "Publish", request);
        Assert.Equal(WsusErrorKinds.Input, result.ErrorKind);
        Assert.Equal(@"The staged file path '..\outside.txt' points outside the content folder.", result.Error);
    }

    private const string Tool2 = "bbbbbbbb-0000-0000-0000-000000000002";

    [Fact]
    public async Task ApprovesWithADeadlineAsUtcAndLeavesAnApprovalWithoutOneAlone()
    {
        var request = AddTo(Request(), "Action", "Approve", "PackageIds", new JsonArray(Tool2));
        request["GroupName"] = "Pilot";
        request["DeadlineUtc"] = "2027-03-04T05:06:07.0000000Z";

        var (result, log) = await StandIn("Default", "SetState", request);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["approve Tool 2 Pilot Install 2027-03-04T05:06:07.0000000Z"], log);
        Assert.True(WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.Approve).Single().Ok);
    }

    [Fact]
    public async Task ReadsADeadlineWithNoZoneAsUtc()
    {
        var request = AddTo(Request(), "Action", "Approve", "PackageIds", new JsonArray(Tool2));
        request["GroupName"] = "Pilot";
        request["DeadlineUtc"] = "2027-03-04 05:06";

        var (_, log) = await StandIn("Default", "SetState", request);

        Assert.Equal(["approve Tool 2 Pilot Install 2027-03-04T05:06:00.0000000Z"], log);
    }

    [Fact]
    public async Task RefusesADeadlineThatIsNotADateBeforeItTouchesAnUpdate()
    {
        var request = AddTo(Request(), "Action", "Approve", "PackageIds", new JsonArray(Tool2));
        request["GroupName"] = "Pilot";
        request["DeadlineUtc"] = "next Friday-ish";

        var (result, log) = await StandIn("Default", "SetState", request);

        Assert.False(result.Ok);
        Assert.Equal(WsusErrorKinds.Input, result.ErrorKind);
        Assert.Equal("The deadline 'next Friday-ish' is not a date and time.", result.Error);
        Assert.Empty(log);
    }

    [Fact]
    public async Task ApprovesTheRemovalOfAnUpdateThatSupportsIt()
    {
        var request = AddTo(Request(), "Action", "ApproveRemoval", "PackageIds", new JsonArray(Tool2));
        request["GroupName"] = "Pilot";

        var (result, log) = await StandIn("RemovalSupported", "SetState", request);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["approve Tool 2 Pilot Uninstall no deadline"], log);
    }

    [Fact]
    public async Task RefusesTheRemovalOfAnUpdateThatDoesNotSupportItWithTheReasonAndTheWayOut()
    {
        var request = AddTo(Request(), "Action", "ApproveRemoval", "PackageIds", new JsonArray(Tool2));
        request["GroupName"] = "Pilot";

        var (result, log) = await StandIn("Default", "SetState", request);

        Assert.True(result.Ok, result.Error);
        var row = WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.ApproveRemoval).Single();
        Assert.False(row.Ok);
        Assert.Contains("does not support removal", row.Message);
        Assert.Contains("ConfigMgr, Intune or a script", row.Message);
        Assert.Empty(log);
    }

    [Fact]
    public async Task DoesNotApproveAnExpiredUpdateForInstall()
    {
        var request = AddTo(Request(), "Action", "Approve", "PackageIds", new JsonArray("bbbbbbbb-0000-0000-0000-000000000005"));
        request["GroupName"] = "Pilot";

        var (result, log) = await StandIn("Default", "SetState", request);

        var row = WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.Approve).Single();
        Assert.False(row.Ok);
        Assert.Contains("expired", row.Message);
        Assert.Empty(log);
    }

    [Fact]
    public async Task RemoveDeletesTheFolderNamedByTheIdAndTheFolderNamedByTitleAndId()
    {
        var request = AddTo(Request(), "Action", "Remove", "PackageIds", new JsonArray(Tool2));

        var (result, log) = await StandIn("RemoveFolders", "SetState", request);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["decline Tool 2", "delete " + Tool2, "folder " + Tool2, "folder Tool 2_BBBBBBBB-0000-0000-0000-000000000002"], log);
        var row = WsusAdminClient.ReadStateResults(result.Data!["Results"] as JsonArray, WsusUpdateActions.Remove).Single();
        Assert.True(row.Ok);
        Assert.DoesNotContain("not deleted", row.Message);
    }

    [Fact]
    public async Task ListsTheRevisionAndTheApprovalTextOfEachUpdate()
    {
        var (result, _) = await StandIn("Default", "List", Request());

        var row = Assert.Single(WsusAdminClient.ReadPublishedUpdates(result.Data!["Rows"] as JsonArray, false));
        Assert.Equal(1, row.Revision);
        Assert.Equal(row.ApprovedGroups, row.ApprovedFor);
    }

    [Fact]
    public async Task CleanupRunsTheServerCleanupThenDeletesOnlyTheOldOrphanFolders()
    {
        var (result, log) = await StandIn("Cleanup", "Cleanup", Request());

        Assert.True(result.Ok, result.Error);
        var cleanup = WsusAdminClient.ReadCleanup(result.Data!);
        Assert.True(cleanup.CleanupOk);
        Assert.Equal(2048, cleanup.DiskSpaceFreed);
        Assert.Equal(3, cleanup.ExpiredUpdatesDeclined);
        Assert.True(cleanup.FoldersRead);
        // The id folder and the Title_Id folder go. The folder of a live update, a young folder and a folder without an id stay.
        Assert.Equal(["cleanup", "folder cccccccc-0000-0000-0000-000000000001", "folder Old Tool_cccccccc-0000-0000-0000-000000000002"], log);
        Assert.Equal(2, cleanup.FoldersDeleted);
        Assert.Equal(1, cleanup.FoldersSkipped);
        Assert.Equal(1, cleanup.FoldersFailed);
        Assert.Contains("in use by another process", cleanup.Folders.Single(f => f.Name.EndsWith("0004")).Message);
        Assert.DoesNotContain(cleanup.Folders, f => f.Name == "Notes" || f.Name.StartsWith("aaaaaaaa"));
    }

    [Fact]
    public async Task CleanupWithNoUpdateOnTheServerTreatsEveryOldFolderWithAnIdAsAnOrphan()
    {
        var (result, log) = await StandIn("CleanupNoUpdates", "Cleanup", Request());

        Assert.True(result.Ok, result.Error);
        var cleanup = WsusAdminClient.ReadCleanup(result.Data!);
        Assert.True(cleanup.FoldersRead);
        Assert.Equal(["cleanup", "folder aaaaaaaa-0000-0000-0000-000000000001", "folder cccccccc-0000-0000-0000-000000000001", "folder Old Tool_cccccccc-0000-0000-0000-000000000002"], log);
        Assert.Equal(3, cleanup.FoldersDeleted);
        Assert.DoesNotContain(cleanup.Folders, f => f.Name == "Notes");
    }

    [Fact]
    public async Task CleanupDeletesNoFolderWhenTheFoldersCannotBeRead()
    {
        var (result, log) = await StandIn("FoldersFail", "Cleanup", Request());

        Assert.True(result.Ok, result.Error);
        var cleanup = WsusAdminClient.ReadCleanup(result.Data!);
        Assert.False(cleanup.FoldersRead);
        Assert.Equal("Access to the share is denied.", cleanup.FoldersError);
        Assert.Empty(cleanup.Folders);
        Assert.Equal(["cleanup"], log);
    }

    [Fact]
    public async Task CleanupStillDeletesOrphanFoldersWhenTheServerCleanupFails()
    {
        var (result, log) = await StandIn("CleanupFails", "Cleanup", Request());

        Assert.True(result.Ok, result.Error);
        var cleanup = WsusAdminClient.ReadCleanup(result.Data!);
        Assert.False(cleanup.CleanupOk);
        Assert.Equal("The cleanup service is busy.", cleanup.CleanupMessage);
        Assert.Equal(2, cleanup.FoldersDeleted);
        Assert.DoesNotContain("cleanup", log);
    }

    [Fact]
    public async Task CleanupWithNoMinimumAgeAlsoDeletesTheYoungOrphanFolder()
    {
        var request = Request();
        request["MinimumAgeMinutes"] = 0;

        var (result, log) = await StandIn("Cleanup", "Cleanup", request);

        var cleanup = WsusAdminClient.ReadCleanup(result.Data!);
        Assert.Equal(3, cleanup.FoldersDeleted);
        Assert.Equal(0, cleanup.FoldersSkipped);
        Assert.Contains("folder cccccccc-0000-0000-0000-000000000003", log);
    }

    [Fact]
    public async Task ReviseChangesTheTitleAndDescriptionOfOneUpdateAndReportsBothRevisions()
    {
        var request = Request();
        request["PackageId"] = Tool2;
        request["Title"] = "Tool 2 (new title)";
        request["Description"] = "New text";

        var (result, log) = await StandIn("Default", "Revise", request);

        Assert.True(result.Ok, result.Error);
        var revision = WsusAdminClient.ReadRevision(result.Data!);
        Assert.True(revision.Ok);
        Assert.Equal(1, revision.OldRevision);
        Assert.Equal(2, revision.NewRevision);
        Assert.Equal(["revise Tool 2 (new title) | New text"], log);
    }

    [Fact]
    public async Task ReviseRefusesAnExpiredUpdateAndAnUnknownUpdateAndAnEmptyTitle()
    {
        var expired = Request(); expired["PackageId"] = "bbbbbbbb-0000-0000-0000-000000000005"; expired["Title"] = "T";
        var unknown = Request(); unknown["PackageId"] = "bbbbbbbb-0000-0000-0000-0000000000ff"; unknown["Title"] = "T";
        var empty = Request(); empty["PackageId"] = Tool2; empty["Title"] = " ";

        var (expiredResult, log) = await StandIn("Default", "Revise", expired);
        var (unknownResult, _) = await StandIn("Default", "Revise", unknown);
        var (emptyResult, _) = await StandIn("Default", "Revise", empty);

        Assert.True(expiredResult.Ok, expiredResult.Error);
        Assert.True(unknownResult.Ok, unknownResult.Error);
        Assert.Contains("expired", WsusAdminClient.ReadRevision(expiredResult.Data!).Message);
        Assert.Empty(log);
        Assert.Contains("no update with id", WsusAdminClient.ReadRevision(unknownResult.Data!).Message);
        Assert.Equal(WsusErrorKinds.Input, emptyResult.ErrorKind);
        Assert.Equal("The title cannot be empty.", emptyResult.Error);
    }

    [Fact]
    public async Task PublishWithReviseRevisesTheExistingUpdateInsteadOfPublishingAgain()
    {
        var request = Request();
        request["ExistingPackageId"] = Tool2;
        request["Revise"] = true;
        request["ReviseTitle"] = "Tool 2 (new title)";
        request["ReviseDescription"] = "New text";
        request["ApprovalGroup"] = "Pilot";

        var (result, log) = await StandIn("Default", "Publish", request);

        Assert.True(result.Ok, result.Error);
        Assert.False(WsusAdminClient.Bool(result.Data, "Published"));
        Assert.True(WsusAdminClient.Bool(result.Data, "Revised"));
        Assert.Equal("", WsusAdminClient.Str(result.Data, "ReviseError"));
        Assert.Equal(["revise Tool 2 (new title) | New text"], log);
        Assert.True(WsusAdminClient.Bool(result.Data!["Approval"]!.AsObject(), "Ok"));
    }

    [Fact]
    public async Task AFailedRevisionIsReportedAndTheApprovalStillRuns()
    {
        var request = Request();
        request["ExistingPackageId"] = Tool2;
        request["Revise"] = true;
        request["ReviseTitle"] = "Tool 2 (new title)";
        request["ReviseDescription"] = "New text";
        request["ApprovalGroup"] = "Pilot";

        var (result, _) = await StandIn("ReviseFails", "Publish", request);

        Assert.True(result.Ok, result.Error);
        Assert.False(WsusAdminClient.Bool(result.Data, "Revised"));
        Assert.Contains("Verification of file signature failed", WsusAdminClient.Str(result.Data, "ReviseError"));
        Assert.True(WsusAdminClient.Bool(result.Data!["Approval"]!.AsObject(), "Ok"));
    }

    [Fact]
    public async Task AFailedLookupBeforeTheRevisionIsReportedAndTheApprovalStillRuns()
    {
        var request = Request();
        request["ExistingPackageId"] = Tool2;
        request["Revise"] = true;
        request["ReviseTitle"] = "Tool 2 (new title)";
        request["ReviseDescription"] = "New text";
        request["ApprovalGroup"] = "Pilot";

        var (result, _) = await StandIn("RevisionLookupFails", "Publish", request);

        Assert.True(result.Ok, result.Error);
        Assert.False(WsusAdminClient.Bool(result.Data, "Revised"));
        Assert.Contains("lookup timed out", WsusAdminClient.Str(result.Data, "ReviseError"));
        Assert.True(WsusAdminClient.Bool(result.Data!["Approval"]!.AsObject(), "Ok"));
    }

    [Fact]
    public async Task ARevisionWithoutAnExistingUpdateIsRefused()
    {
        var request = Request();
        request["Revise"] = true;
        request["Plan"] = new JsonObject { ["PackageId"] = Guid.NewGuid().ToString() };

        var (result, _) = await StandIn("Default", "Publish", request);

        Assert.Equal(WsusErrorKinds.Input, result.ErrorKind);
        Assert.Equal("A revision needs the id of the update to revise.", result.Error);
    }

    [Fact]
    public async Task PrepareReturnsTheUpdatesUnderAFormerIdentityTagAsCandidates()
    {
        var request = Request();
        request["IdentityTag"] = "AppPackager:catalog:other/default";
        var (none, _) = await StandIn("Default", "PublishPrepare", (JsonObject)request.DeepClone());
        request["FormerIdentityTags"] = new JsonArray("AppPackager:catalog:package-tool/default");
        var (former, _) = await StandIn("Default", "PublishPrepare", request);

        Assert.True(none.Ok, none.Error);
        Assert.Empty(none.Data!["Candidates"]!.AsArray());
        Assert.True(former.Ok, former.Error);
        Assert.Single(former.Data!["Candidates"]!.AsArray());
    }

    private JsonObject PublishRequest(string content, string sha256)
    {
        var folder = Path.Combine(_temp.Path, "content-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "setup.exe"), content);
        var request = Request();
        request["ContentFolder"] = folder;
        request["PayloadFiles"] = new JsonArray("setup.exe");
        request["PayloadSha256"] = new JsonArray(sha256);
        request["Plan"] = new JsonObject { ["PackageId"] = Guid.NewGuid().ToString(), ["InstallerFile"] = "setup.exe" };
        return request;
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public async Task APayloadFileWhoseCopyDiffersFromTheStagedHashIsRefusedBeforeThePackageIsBuilt()
    {
        var (result, log) = await StandIn("Default", "Publish", PublishRequest("replaced after staging", Sha256Hex("staged bytes")));

        Assert.False(result.Ok);
        Assert.Equal(WsusErrorKinds.Input, result.ErrorKind);
        Assert.Equal("'setup.exe' changed after it was staged (SHA-256 mismatch); re-run the Stage phase.", result.Error);
        Assert.Empty(log);
    }

    [Fact]
    public async Task APayloadWithoutAnExpectedHashIsRefused()
    {
        var request = PublishRequest("staged bytes", Sha256Hex("staged bytes"));
        request.Remove("PayloadSha256");

        var (result, log) = await StandIn("Default", "Publish", request);

        Assert.Equal(WsusErrorKinds.Input, result.ErrorKind);
        Assert.Equal("The request carries no SHA-256 for 'setup.exe'.", result.Error);
        Assert.Empty(log);
    }

    [Fact]
    public async Task APayloadWhoseCopyMatchesItsHashIsPackagedFromThePrivateCopy()
    {
        var (result, log) = await StandIn("Default", "Publish", PublishRequest("staged bytes", Sha256Hex("staged bytes").ToLowerInvariant()));

        Assert.True(result.Ok, result.Error);
        Assert.Equal(["package setup.exe staged bytes", "publish"], log);
    }

    private static JsonObject AddTo(JsonObject request, string key1, string value1, string key2, JsonNode value2)
    {
        request[key1] = value1;
        request[key2] = value2;
        return request;
    }
}
