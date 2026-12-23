using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The run gate of the Packages page (B3-6, B3-7): every entry point takes it through one helper, a second entry never replaces the
/// cancellation source of the run that is active, and a Cancel of one run never disables Cancel in the next. The vendor address of a row
/// opens only as https (B3-8), and a failed grid load ends in the log (B3-9).
/// </summary>
public sealed class RunGateTests
{
    private static PackagesViewModel Page() => PublishRunKit.Create(new SettingsService(), new PublishRunKit.Dialogs());

    private static T Call<T>(PackagesViewModel page, string method, params object?[] args) =>
        (T)typeof(PackagesViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, args)!;

    private static CancellationTokenSource? Source(PackagesViewModel page) =>
        (CancellationTokenSource?)typeof(PackagesViewModel).GetField("_operationCts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);

    private static void Release(PackagesViewModel page) => page.IsOperationRunning = false;

    [Fact]
    public void ASecondEntryDoesNotTakeTheGateOrReplaceTheSourceOfTheActiveRun()
    {
        var page = Page();
        try
        {
            Assert.True(Call<bool>(page, "TryBeginOperation"));
            var first = Source(page)!;

            Assert.False(Call<bool>(page, "TryBeginOperation"));
            Assert.False(Call<bool>(page, "TryBeginOperationWithoutToken"));

            Assert.True(page.IsOperationRunning);
            Assert.Same(first, Source(page));
            Assert.False(first.IsCancellationRequested);
        }
        finally { Release(page); }
    }

    [Fact]
    public async Task ACheckThatStartsWhileARunIsActiveIsRefusedAndLeavesTheRunAlone()
    {
        var page = Page();
        try
        {
            Assert.True(Call<bool>(page, "TryBeginOperation"));
            var first = Source(page)!;

            var tally = await Call<Task<PackagingRunTally>>(page, "RunCheckLatestOnList", new List<PackagerInfo> { new() { Uid = "a", Application = "A" } }, "Checking...", "Latest check");

            Assert.True(tally.Cancelled);
            Assert.True(page.IsOperationRunning);
            Assert.Same(first, Source(page));
            Assert.Contains("Latest check skipped: another operation is running.", page.LogText);
        }
        finally { Release(page); }
    }

    [Fact]
    public async Task ACveCheckThatStartsWhileARunIsActiveGivesNothingAndLeavesTheRunAlone()
    {
        var page = Page();
        try
        {
            Assert.True(Call<bool>(page, "TryBeginOperation"));
            var first = Source(page)!;

            Assert.Null(await page.RunCveCheckAsync([new PackagerInfo { Uid = "a", Application = "A" }], force: false));

            Assert.True(page.IsOperationRunning);
            Assert.Same(first, Source(page));
        }
        finally { Release(page); }
    }

    [Fact]
    public void ACancelOfOneRunDoesNotDisableCancelInTheNextSourceOfTheSameRun()
    {
        var page = Page();
        try
        {
            Assert.True(Call<bool>(page, "TryBeginOperationWithoutToken"));
            // The publish makes its sources one after the other: the version read, the review read, the run.
            Call<object?>(page, "UseNewOperationToken", new CancellationTokenSource());
            Assert.True(page.CancelOperationCommand.CanExecute(null));
            page.CancelOperationCommand.Execute(null);
            Assert.False(page.CancelOperationCommand.CanExecute(null));

            var next = new CancellationTokenSource();
            Call<object?>(page, "UseNewOperationToken", next);

            Assert.True(page.CancelOperationCommand.CanExecute(null));
            page.CancelOperationCommand.Execute(null);
            Assert.True(next.IsCancellationRequested);
        }
        finally { Release(page); }
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\notepad.exe")]
    [InlineData(@"\\server\share\setup.exe")]
    [InlineData("file:///C:/Windows/System32/notepad.exe")]
    [InlineData("http://vendor.example/page")]
    [InlineData("ms-settings:")]
    public void TheVendorAddressOfARowThatIsNotHttpsIsRefusedAndNothingStarts(string address)
    {
        var page = Page();

        page.OpenVendorUrl(new PackagerInfo { Uid = "a", Application = "A", VendorUrl = address });

        Assert.Contains("Link not opened (not https)", page.LogText);
    }

    [Fact]
    public async Task AGridLoadThatFailsEndsInTheLogAndTheStatusLine()
    {
        // The page has no discovery service, so the load fails at its first step, as a definitions folder that cannot be read does.
        var page = Page();

        await Call<Task>(page, "LoadPackagersAsync");

        Assert.Contains("ERROR: the application list was not loaded.", page.LogText);
        Assert.StartsWith("The application list was not loaded.", page.StatusText);
    }
}
