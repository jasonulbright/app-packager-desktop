using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>"ConfigMgr connected" shows only after the site answered. A query that fails returns its failure and throws nothing.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SiteConnectionClaimTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-connection-" + Guid.NewGuid().ToString("N"));
    private readonly string? _saved = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public SiteConnectionClaimTests()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Directory.CreateDirectory(AppDataPaths.Root);
        File.WriteAllText(SettingsService.SettingsPath,
            """{ "FirstRunCompleted": true, "SiteCodeSaved": true, "Systems": { "ConfigMgr": true, "Intune": false, "Wsus": false }, "SiteCode": "P01", "ProviderMachine": "cm01.contoso.com", "FileShareRoot": "\\\\cm01\\share" }""");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _saved);
        TestCleanup.DeleteDirectory(_root);
    }

    private sealed class Site(SettingsService settings) : MecmQueryService(settings)
    {
        public Func<MecmQueryResult> Answer { get; set; } = MecmQueryResult.NotFound;

        public override Task<MecmQueryResult> QueryVersionAsync(string cmName, CancellationToken ct = default, string? arpName = null) =>
            Task.FromResult(Answer());
    }

    private static (PackagesViewModel ViewModel, Site Site, SiteStateService State) Create()
    {
        var settings = new SettingsService();
        var viewModel = PublishRunKit.Create(settings, new PublishRunKit.Dialogs());
        var site = new Site(settings);
        var state = new SiteStateService(settings.Load, () => true, _ => { }, _ => { });
        PublishRunKit.Set(viewModel, "_mecmQueryService", site);
        PublishRunKit.Set(viewModel, "_siteState", state);
        return (viewModel, site, state);
    }

    private static Task TestAsync(PackagesViewModel viewModel) =>
        (Task)typeof(PackagesViewModel).GetMethod("TestMecmConnectionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null)!;

    private static void Note(PackagesViewModel viewModel, MecmQueryResult result) =>
        typeof(PackagesViewModel).GetMethod("NoteSiteQuery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, [result]);

    [Theory]
    [InlineData("ERROR:CM_CMDLETS_NOT_AVAILABLE", "console")]
    [InlineData("ERROR:SITE_DRIVE_FAILED", "site drive")]
    [InlineData("ERROR:SITE_CODE_MISMATCH", "does not serve this site code")]
    [InlineData("ERROR:QUERY_FAILED", "did not complete")]
    [InlineData("query timed out after 60s", "did not answer")]
    [InlineData("query exited 1", "Code query exited 1.")]
    public async Task ATestWhoseQueryFailsReadsFailedAndSaysWhy(string reason, string said)
    {
        using var scope = SiteContext.Scope(null, _root);
        var (viewModel, site, state) = Create();
        site.Answer = () => MecmQueryResult.Failure(reason);

        await TestAsync(viewModel);

        Assert.Equal(ConfigMgrConnectionState.Failed, state.ConfigMgr);
        Assert.Equal(SystemState.Failed, state.Current.For("ConfigMgr").State);
        Assert.Contains("ConfigMgr: Connection failed", viewModel.LogText);
        Assert.Contains(said, viewModel.LogText);
        Assert.DoesNotContain("Connected to site", viewModel.LogText);
    }

    [Fact]
    public async Task ATestThatTheSiteAnswersReadsConnected()
    {
        using var scope = SiteContext.Scope(null, _root);
        var (viewModel, _, state) = Create();

        await TestAsync(viewModel);

        Assert.Equal(ConfigMgrConnectionState.Connected, state.ConfigMgr);
        Assert.Contains("ConfigMgr: Connected to site P01", viewModel.LogText);
    }

    [Theory]
    [InlineData("ERROR:SITE_DRIVE_FAILED", ConfigMgrConnectionState.Failed)]
    [InlineData("query timed out after 60s", ConfigMgrConnectionState.Failed)]
    [InlineData("ERROR:QUERY_FAILED", ConfigMgrConnectionState.Unknown)]
    public async Task ALaterQueryThatFailsDoesNotLeaveConnectedOnScreen(string reason, ConfigMgrConnectionState after)
    {
        using var scope = SiteContext.Scope(null, _root);
        var (viewModel, _, state) = Create();
        await TestAsync(viewModel);

        Note(viewModel, MecmQueryResult.Failure(reason));

        Assert.Equal(after, state.ConfigMgr);
        Note(viewModel, MecmQueryResult.NotFound());
        Assert.Equal(ConfigMgrConnectionState.Connected, state.ConfigMgr);
    }
}
