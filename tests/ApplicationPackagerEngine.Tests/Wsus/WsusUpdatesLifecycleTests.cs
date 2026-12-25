using System.Text;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests.Wsus;

/// <summary>The WSUS Updates window buttons of the update life: deadline, approval for removal, Expire Superseded, Clean Up Server and Export CSV.</summary>
[Trait("Tier", "Full")]
public sealed class WsusUpdatesLifecycleTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static WsusPublishedUpdate Update(string title, Guid id, bool superseded = false, bool expired = false, int revision = 1, string approvalText = "") =>
        new(id.ToString(), title, "Update", "AppPackager:catalog:x/default", "1.0", DateTimeOffset.Now, "2026-10-03 10:00", "", false, superseded, expired, revision, approvalText);

    private static WsusUpdatesViewModel Window(FakeWsusAdminClient client, FakeWsusPrompts? prompts = null) =>
        new(client, new WsusSettings { ServerName = "wsus01", ApprovalGroup = "Pilot" }, prompts ?? new FakeWsusPrompts());

    [Fact]
    public async Task ApproveTakesTheDeadlineAsUtc()
    {
        var client = new FakeWsusAdminClient();
        var vm = Window(client);
        vm.SetSelection([Update("A", Guid.NewGuid())]);
        vm.DeadlineText = "2026-12-31 18:00";

        await vm.ApproveCommand.ExecuteAsync(null);

        Assert.Contains("SetState:Approve:Pilot", client.Calls);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero), client.LastDeadline);
    }

    [Fact]
    public async Task ApproveWithNoDeadlineTextSendsNoDeadline()
    {
        var client = new FakeWsusAdminClient();
        var vm = Window(client);
        vm.SetSelection([Update("A", Guid.NewGuid())]);

        await vm.ApproveCommand.ExecuteAsync(null);

        Assert.Null(client.LastDeadline);
    }

    [Fact]
    public async Task ADeadlineThatIsNotADateStopsTheApprovalBeforeTheServerCall()
    {
        var client = new FakeWsusAdminClient();
        var vm = Window(client);
        vm.SetSelection([Update("A", Guid.NewGuid())]);
        vm.DeadlineText = "soon";

        await vm.ApproveCommand.ExecuteAsync(null);
        await vm.ApproveRemovalCommand.ExecuteAsync(null);

        Assert.Equal("The deadline 'soon' is not a date and time. Use UTC, for example 2026-12-31 18:00.", vm.SummaryText);
        Assert.DoesNotContain(client.Calls, c => c.StartsWith("SetState", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheDeadlineDoesNotBlockDeclineOrExpire()
    {
        var client = new FakeWsusAdminClient();
        var vm = Window(client);
        vm.SetSelection([Update("A", Guid.NewGuid())]);
        vm.DeadlineText = "soon";

        await vm.DeclineCommand.ExecuteAsync(null);

        Assert.Contains("SetState:Decline:Pilot", client.Calls);
        Assert.Null(client.LastDeadline);
    }

    [Fact]
    public async Task ApproveForRemovalNeedsASelectionAndAGroupAndReportsUnderItsOwnName()
    {
        var client = new FakeWsusAdminClient();
        var vm = Window(client);
        await vm.ApproveRemovalCommand.ExecuteAsync(null);
        Assert.Equal("Select one or more updates first.", vm.SummaryText);

        vm.SetSelection([Update("A", Guid.NewGuid())]);
        vm.GroupText = " ";
        await vm.ApproveRemovalCommand.ExecuteAsync(null);
        Assert.Equal("Enter or choose a computer group to approve for.", vm.SummaryText);

        vm.GroupText = "Pilot";
        vm.DeadlineText = "2026-12-31T18:00:00Z";
        await vm.ApproveRemovalCommand.ExecuteAsync(null);
        Assert.Contains("SetState:ApproveRemoval:Pilot", client.Calls);
        Assert.Equal("Approve for removal: 1 of 1 update(s) done.", vm.SummaryText);
        Assert.NotNull(client.LastDeadline);
    }

    [Fact]
    public async Task ApproveForRemovalShowsWhyWsusRefusedIt()
    {
        var client = new FakeWsusAdminClient { StateResult = id => new WsusItemResult(id.ToString(), "A", false, "The update does not support removal.") };
        var vm = Window(client);
        vm.SetSelection([Update("A", Guid.NewGuid())]);

        await vm.ApproveRemovalCommand.ExecuteAsync(null);

        Assert.Equal("Approve for removal: 0 of 1 update(s) done. A: The update does not support removal.", vm.SummaryText);
    }

    [Fact]
    public async Task ExpireSupersededAsksThenExpiresOnlyTheSupersededUpdatesThatAreNotExpired()
    {
        var old = Guid.NewGuid();
        var client = new FakeWsusAdminClient { Updates = [Update("Current", Guid.NewGuid()), Update("Old", old, superseded: true), Update("Gone", Guid.NewGuid(), superseded: true, expired: true)] };
        var prompts = new FakeWsusPrompts { Answer = false };
        var vm = Window(client, prompts);
        await vm.LoadAsync();

        await vm.ExpireSupersededCommand.ExecuteAsync(null);

        Assert.StartsWith("Expire Superseded Updates: Expire 1 superseded update(s) on wsus01?", prompts.Questions[0]);
        Assert.DoesNotContain(client.Calls, c => c.StartsWith("SetState", StringComparison.Ordinal));

        prompts.Answer = true;
        await vm.ExpireSupersededCommand.ExecuteAsync(null);

        Assert.Contains("SetState:Expire:Pilot", client.Calls);
        Assert.Equal("Expire: 1 of 1 update(s) done.", vm.SummaryText);
    }

    [Fact]
    public async Task ExpireSupersededSaysSoWhenNothingIsLeftToExpire()
    {
        var client = new FakeWsusAdminClient { Updates = [Update("Current", Guid.NewGuid())] };
        var prompts = new FakeWsusPrompts();
        var vm = Window(client, prompts);
        await vm.LoadAsync();

        await vm.ExpireSupersededCommand.ExecuteAsync(null);

        Assert.Equal("No superseded update is left to expire.", vm.SummaryText);
        Assert.Empty(prompts.Questions);
        Assert.DoesNotContain(client.Calls, c => c.StartsWith("SetState", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanUpServerAsksThenReportsBothStepsAndReadsTheListAgain()
    {
        var client = new FakeWsusAdminClient
        {
            Cleanup = new WsusCleanupResult("wsus01", true, "", 2048, 1, true, "", [new WsusCleanupFolder("a", true, false, "")])
        };
        var prompts = new FakeWsusPrompts { Answer = false };
        var vm = Window(client, prompts);

        await vm.CleanUpServerCommand.ExecuteAsync(null);

        Assert.StartsWith("Clean Up Server: Clean up wsus01?", prompts.Questions[0]);
        Assert.Contains("cannot be undone", prompts.Questions[0]);
        Assert.DoesNotContain("CleanUp", client.Calls);

        prompts.Answer = true;
        await vm.CleanUpServerCommand.ExecuteAsync(null);

        Assert.Equal(["CleanUp", "List:False", "Groups"], client.Calls.Where(c => c is "CleanUp" or "Groups" || c.StartsWith("List", StringComparison.Ordinal)).ToList());
        Assert.Equal("WSUS cleanup done: 1 expired update(s) declined, 2 KB freed; package folders without an update: 1 deleted.", vm.SummaryText);
        Assert.True(vm.Idle);
    }

    [Fact]
    public async Task CleanUpServerShowsAFailureAndUnlocksTheWindow()
    {
        var client = new FakeWsusAdminClient { Failure = new WsusOperationException(WsusErrorKinds.ApiMissing, "No connection.") };
        var vm = Window(client);

        await vm.CleanUpServerCommand.ExecuteAsync(null);

        Assert.StartsWith("Clean Up Server failed: No connection.", vm.SummaryText);
        Assert.True(vm.Idle);
    }

    [Fact]
    public async Task ExportCsvWritesTheListAsUtf8WithAByteOrderMark()
    {
        var path = Path.Combine(_temp.Path, "list.csv");
        var client = new FakeWsusAdminClient { Updates = [Update("Tool, \"one\"", Guid.NewGuid(), revision: 3, approvalText: "Pilot (deadline 2026-12-31 18:00 UTC)")] };
        var prompts = new FakeWsusPrompts { CsvPath = path };
        var vm = Window(client, prompts);
        await vm.LoadAsync();

        vm.ExportCsvCommand.Execute(null);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.StartsWith("Title,Type,Version,Revision,Created,Approved For,", text);
        Assert.Contains("\"Tool, \"\"one\"\"\",Update,1.0,3,2026-10-03 10:00,Pilot (deadline 2026-12-31 18:00 UTC),", text);
        Assert.Equal($"Exported 1 update(s) to {path}.", vm.SummaryText);
        Assert.Equal("wsus-updates-wsus01.csv", prompts.Questions.Single());
    }

    [Fact]
    public async Task ExportCsvWritesNothingWhenTheListIsEmptyOrTheDialogIsCancelled()
    {
        var path = Path.Combine(_temp.Path, "none.csv");
        var empty = Window(new FakeWsusAdminClient(), new FakeWsusPrompts { CsvPath = path });
        await empty.LoadAsync();
        empty.ExportCsvCommand.Execute(null);
        Assert.Equal("There are no updates to export.", empty.SummaryText);

        var cancelled = Window(new FakeWsusAdminClient { Updates = [Update("A", Guid.NewGuid())] }, new FakeWsusPrompts { CsvPath = null });
        await cancelled.LoadAsync();
        cancelled.ExportCsvCommand.Execute(null);

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ExportCsvShowsAFailureToWrite()
    {
        var vm = Window(new FakeWsusAdminClient { Updates = [Update("A", Guid.NewGuid())] }, new FakeWsusPrompts { CsvPath = Path.Combine(_temp.Path, "missing-folder", "x.csv") });
        await vm.LoadAsync();

        vm.ExportCsvCommand.Execute(null);

        Assert.StartsWith("The export failed: ", vm.SummaryText);
    }

    [Fact]
    public void TheConfirmationTextsNameTheServerAndTheCount()
    {
        Assert.Contains("Expire 3 superseded update(s) on wsus01?", WsusUpdatesViewModel.SupersededConfirmation(3, "wsus01"));
        Assert.Contains($"changed in the last {WsusAdminClient.DefaultCleanupMinimumAgeMinutes} minutes stays", WsusUpdatesViewModel.CleanUpConfirmation("wsus01"));
        Assert.Equal("Approve for removal", WsusUpdatesViewModel.ActionLabel(WsusUpdateActions.ApproveRemoval));
        Assert.Equal("Approve", WsusUpdatesViewModel.ActionLabel(WsusUpdateActions.Approve));
    }
}
