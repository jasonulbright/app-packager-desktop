using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests.SiteHygiene;

/// <summary>
/// The save of the Live options of the Site Hygiene page through the real settings file (Q-186 review): the page owns the Live and
/// Alerts options only, so a save keeps Encrypt the connection and every other stored setting. Each test has its own data root.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SiteHygieneLiveSaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-livesave-" + Guid.NewGuid().ToString("N"));
    private readonly string? _savedRoot = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public SiteHygieneLiveSaveTests()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Directory.CreateDirectory(AppDataPaths.Root);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _savedRoot);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static SettingsService Stored(SiteHygieneLiveSettings? live)
    {
        var service = new SettingsService();
        var settings = service.Load();
        settings.DiscoverySqlServer = "sql.ab1.example.com";
        settings.DiscoverySqlDatabase = "CM_AB1";
        settings.SiteDatabaseSignIn = new SiteDatabaseSignInSettings { Account = "SqlLogin", UserName = "apd_reader" };
        settings.CompanyName = "Example Corp";
        settings.SiteHygieneLive = live;
        service.Save(settings);
        return service;
    }

    private static (SiteHygienePageHarness H, SiteHygieneViewModel Vm) Page(SettingsService service)
    {
        var h = new SiteHygienePageHarness { Settings = service.Load() };
        // The page saves through the real preferences and the real settings file, as the desktop does.
        h.Live!.Stored = (options, server, database) => Assert.True(SiteHygieneLivePreferences.Save(service, options, server, database));
        return (h, h.Create());
    }

    [Fact]
    public async Task ASaveOfTheLivePageKeepsEncryptTheConnection()
    {
        var service = Stored(new SiteHygieneLiveSettings { EncryptSql = true });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();
        vm.RefreshMinutes = vm.RefreshIntervals.First(c => c != vm.RefreshMinutes);
        var chosen = vm.RefreshMinutes;

        await vm.TestSqlCommand.ExecuteAsync(null);

        Assert.NotEmpty(h.Live!.LiveSaves);
        var after = new SettingsService().Load();
        Assert.True(after.SiteHygieneLive?.EncryptSql, "Encrypt the connection was lost by the save of the Live page.");
        Assert.Equal(chosen, after.SiteHygieneLive?.RefreshMinutes);
        Assert.True(SiteHygieneLivePreferences.ToLiveSettings(after).EncryptSql);
    }

    [Fact]
    public async Task OpeningTheLivePageAndTestingSqlWritesNothingWhenNoOptionChanged()
    {
        var service = Stored(new SiteHygieneLiveSettings { EncryptSql = true, RefreshMinutes = 15, TrustSqlCertificate = true });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();

        await vm.TestSqlCommand.ExecuteAsync(null);

        Assert.Empty(h.Live!.LiveSaves);
    }

    [Fact]
    public async Task ASaveForAnEncryptSettingThatSettingsChangedAfterThePageLoadedKeepsTheNewValue()
    {
        var service = Stored(new SiteHygieneLiveSettings { EncryptSql = true });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();
        var changed = service.Load();
        changed.SiteHygieneLive!.EncryptSql = false;
        service.Save(changed);
        vm.RefreshMinutes = vm.RefreshIntervals.First(c => c != vm.RefreshMinutes);

        await vm.TestSqlCommand.ExecuteAsync(null);

        Assert.NotEmpty(h.Live!.LiveSaves);
        Assert.False(new SettingsService().Load().SiteHygieneLive?.EncryptSql);
    }

    [Fact]
    public async Task ASaveOfTheLivePageKeepsATrustServerCertificateThatSettingsChangedAfterThePageLoaded()
    {
        var service = Stored(new SiteHygieneLiveSettings { TrustSqlCertificate = true });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();
        Assert.True(vm.TrustSqlCertificate);
        // The operator clears the option in Settings, ConfigMgr and saves.
        var changed = service.Load();
        changed.SiteHygieneLive!.TrustSqlCertificate = false;
        service.Save(changed);
        // The page reads the settings through the harness, which holds one object: it shows the file after the change.
        h.Settings = service.Load();
        vm.RefreshMinutes = vm.RefreshIntervals.First(c => c != vm.RefreshMinutes);

        // A connection of the page uses the stored value, not the value that the page loaded.
        Assert.False(vm.CurrentLiveSettings().TrustSqlCertificate);
        await vm.TestSqlCommand.ExecuteAsync(null);

        Assert.NotEmpty(h.Live!.LiveSaves);
        Assert.False(new SettingsService().Load().SiteHygieneLive?.TrustSqlCertificate, "The save of the Live page turned the certificate check off again.");
    }

    [Fact]
    public async Task TheCheckBoxOfTheCertificateFollowsTheStoredValueWhileTheServerOfThePageIsEdited()
    {
        var service = Stored(new SiteHygieneLiveSettings { TrustSqlCertificate = true });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();
        Assert.True(vm.TrustSqlCertificate);
        // The server of the page is edited and not saved (the save fails), so the page keeps the server it shows.
        h.Live!.Stored = (_, _, _) => throw new IOException("The settings file is locked.");
        vm.LiveSqlServer = "other.ab1.example.com";
        // Settings, ConfigMgr clears the option.
        var changed = service.Load();
        changed.SiteHygieneLive!.TrustSqlCertificate = false;
        service.Save(changed);
        h.Settings = service.Load();

        await vm.OnNavigatedToAsync();

        Assert.Equal("other.ab1.example.com", vm.LiveSqlServer);
        Assert.False(vm.TrustSqlCertificate);
        Assert.False(vm.CurrentLiveSettings().TrustSqlCertificate);
    }

    [Fact]
    public async Task ATrustServerCertificateThatTheOperatorChangedOnThePageIsSavedOnce()
    {
        var service = Stored(new SiteHygieneLiveSettings { TrustSqlCertificate = false });
        var (h, vm) = Page(service);
        await vm.OnNavigatedToAsync();
        vm.TrustSqlCertificate = true;
        Assert.True(vm.CurrentLiveSettings().TrustSqlCertificate);

        await vm.TestSqlCommand.ExecuteAsync(null);

        Assert.True(new SettingsService().Load().SiteHygieneLive?.TrustSqlCertificate);
        var saves = h.Live!.LiveSaves.Count;
        // Settings changes it back; the page made no change since its save.
        var changed = service.Load();
        changed.SiteHygieneLive!.TrustSqlCertificate = false;
        service.Save(changed);
        h.Settings = service.Load();
        vm.RefreshMinutes = vm.RefreshIntervals.First(c => c != vm.RefreshMinutes);
        await vm.TestSqlCommand.ExecuteAsync(null);
        Assert.True(h.Live.LiveSaves.Count > saves);
        Assert.False(new SettingsService().Load().SiteHygieneLive?.TrustSqlCertificate);
    }

    [Fact]
    public void TheSaveOfTheLiveOptionsChangesOnlyTheValuesOfThePage()
    {
        // Every option of the stored Live settings is set, so a field that the save drops shows.
        var full = new SiteHygieneLiveSettings();
        foreach (var property in typeof(SiteHygieneLiveSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.PropertyType == typeof(bool?)) property.SetValue(full, true);
            else if (property.PropertyType == typeof(int?)) property.SetValue(full, 7);
            else Assert.Fail($"The Live option {property.Name} has a type that this test does not know.");
        }
        var service = Stored(full);
        var before = Node(service.Load());

        Assert.True(SiteHygieneLivePreferences.Save(service, new SiteHygieneLiveSettings(), "sql2.ab1.example.com", "CM_AB2"));

        var after = Node(new SettingsService().Load());
        var owned = new[] { "SiteHygieneLive", "DiscoverySqlServer", "DiscoverySqlDatabase" };
        foreach (var (key, value) in before)
            if (!owned.Contains(key))
                Assert.True(JsonNode.DeepEquals(value, after[key]), $"The save of the Live page changed the setting {key}.");
        Assert.Equal("sql2.ab1.example.com", (string?)after["DiscoverySqlServer"]);
        Assert.Equal("CM_AB2", (string?)after["DiscoverySqlDatabase"]);
        var live = (JsonObject)after["SiteHygieneLive"]!;
        // The page passes every option it owns, null here; only the two values of Settings, ConfigMgr stay, as stored.
        Assert.Equal(["EncryptSql", "TrustSqlCertificate"], live.Where(p => p.Value is not null).Select(p => p.Key).Order().ToArray());
        Assert.True((bool?)live["EncryptSql"]);
        Assert.True((bool?)live["TrustSqlCertificate"]);
    }

    private static JsonObject Node(AppSettings settings) => JsonSerializer.SerializeToNode(settings)!.AsObject();
}
