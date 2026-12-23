using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.AddFlow;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The grid load of the Packages page, through the real view model and a discovery service that a test controls: a load that a later load
/// passed never replaces the grid, whatever it found (rows or none), a load that fails ends in the log and the status line, and the
/// selection of the operator survives a load.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PackagesGridLoadViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "apd-gridload-" + Guid.NewGuid().ToString("N"));
    private readonly Discovery _discovery;
    private readonly PackagesViewModel _page;

    public PackagesGridLoadViewModelTests()
    {
        Directory.CreateDirectory(_folder);
        var settings = new SettingsService();
        _discovery = new Discovery(settings);
        _page = PublishRunKit.Create(settings, new PublishRunKit.Dialogs());

        var inventory = new ApplicationInventoryService(Path.Combine(_folder, "history.db"));
        var state = new SiteStateService(settings.Load, () => true, _ => { }, _ => { });
        PublishRunKit.Set(_page, "_discoveryService", _discovery);
        PublishRunKit.Set(_page, "_inventory", inventory);
        PublishRunKit.Set(_page, "_inventoryProjection", new ApplicationInventoryProjection(inventory));
        // The constructor makes these; the load reads them.
        PublishRunKit.Set(_page, "_followedRows", new HashSet<PackagerInfo>());
        PublishRunKit.Set(_page, "_selection", new SelectionCycle());
        // The load starts a connection test at its end; the site answers that it holds nothing.
        PublishRunKit.Set(_page, "_mecmQueryService", new QuietSite(settings));
        PublishRunKit.Set(_page, "_siteState", state);
        PublishRunKit.Set(_page, "_snackbarService", new FakeSnackbar());
        _page.FailureLogThrottle = new FailureLogThrottle(state, null);
    }

    public void Dispose()
    {
        try { System.Data.SQLite.SQLiteConnection.ClearAllPools(); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"The database pools were not cleared ({ex.GetType().Name})."); }
        TestCleanup.DeleteDirectory(_folder);
    }

    private sealed class QuietSite(SettingsService settings) : MecmQueryService(settings)
    {
        public override Task<MecmQueryResult> QueryVersionAsync(string cmName, CancellationToken ct = default, string? arpName = null) =>
            Task.FromResult(MecmQueryResult.NotFound());
    }

    /// <summary>A discovery service whose answers the test gives, one for each call, in order.</summary>
    private sealed class Discovery(SettingsService settings) : PackagerDiscoveryService(settings)
    {
        public Queue<Func<Task<List<PackagerInfo>>>> Answers { get; } = new();

        public override string? ResolvePackagersRoot() => null;

        public override Task<List<PackagerInfo>> DiscoverAsync(CancellationToken ct = default) => Answers.Dequeue()();

        public override Task<List<PackagerInfo>> DiscoverAllAsync(CancellationToken ct = default) => Task.FromResult(new List<PackagerInfo>());
    }

    private static List<PackagerInfo> Rows(params string[] uids) =>
        [.. uids.Select(uid => new PackagerInfo { Uid = uid, Application = uid.ToUpperInvariant(), Vendor = "Contoso" })];

    private static Task Run(PackagesViewModel page, string method) =>
        (Task)typeof(PackagesViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;

    private Task Load() => Run(_page, "LoadPackagersAsync");

    private string[] Uids() => [.. _page.Packagers.Select(p => p.Uid)];

    [Fact]
    public async Task ALoadThatALaterLoadPassedDoesNotReplaceTheGrid()
    {
        var slow = new TaskCompletionSource<List<PackagerInfo>>();
        _discovery.Answers.Enqueue(() => slow.Task);
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("new-a", "new-b")));

        var first = Load();
        await Load();
        Assert.Equal(["new-a", "new-b"], Uids());

        slow.SetResult(Rows("old-a"));
        await first;

        Assert.Equal(["new-a", "new-b"], Uids());
        Assert.Equal(["new-a", "new-b"], _page.FilteredPackagers.Select(p => p.Uid).ToArray());
    }

    [Fact]
    public async Task ALoadThatFoundNoRowsAndWasPassedDoesNotEmptyTheGrid()
    {
        var slow = new TaskCompletionSource<List<PackagerInfo>>();
        _discovery.Answers.Enqueue(() => slow.Task);
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("new-a")));

        var first = Load();
        await Load();
        slow.SetResult([]);
        await first;

        Assert.Equal(["new-a"], Uids());
        Assert.DoesNotContain("No applications found", _page.StatusText);
    }

    [Fact]
    public async Task ALoadThatFoundNoRowsEmptiesTheGridAndSaysWhy()
    {
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("a")));
        _discovery.Answers.Enqueue(() => Task.FromResult(new List<PackagerInfo>()));

        await Load();
        await Load();

        Assert.Empty(_page.Packagers);
        Assert.StartsWith("No applications found.", _page.StatusText);
    }

    [Fact]
    public async Task TheRowsThatTheOperatorCheckedAreStillCheckedAfterALoad()
    {
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("a", "b")));
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("a", "b")));
        await Load();
        _page.Packagers.Single(p => p.Uid == "a").IsSelected = true;

        await Load();

        Assert.True(_page.Packagers.Single(p => p.Uid == "a").IsSelected);
        Assert.False(_page.Packagers.Single(p => p.Uid == "b").IsSelected);
    }

    [Fact]
    public async Task ALoadThatFailsEndsInTheLogAndTheStatusLineAndKeepsTheGrid()
    {
        _discovery.Answers.Enqueue(() => Task.FromResult(Rows("a")));
        _discovery.Answers.Enqueue(() => Task.FromException<List<PackagerInfo>>(new IOException("The definitions folder cannot be read.")));
        await Load();

        await Load();

        Assert.Contains("ERROR: the application list was not loaded.", _page.LogText);
        Assert.StartsWith("The application list was not loaded.", _page.StatusText);
        Assert.Equal(["a"], Uids());
    }

    [Fact]
    public async Task AStartThatFailsEndsInTheLogAndTheStatusLine()
    {
        var failing = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Task.FromException(new IOException("The definitions folder cannot be read.")));
        typeof(PackagesViewModel).GetField("<LoadPackagersCommand>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_page, failing);

        await Run(_page, "InitializeAsync");

        Assert.Contains("ERROR: the start did not finish.", _page.LogText);
        Assert.StartsWith("The start did not finish.", _page.StatusText);
    }
}
