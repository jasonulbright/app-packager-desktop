using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Tests.SiteHygiene;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests.Discovery;

/// <summary>Review findings of the site database account (Q-186): Encrypt on Site Hygiene Live, an unknown account kind, the password mask and the binding limit.</summary>
public sealed class SiteDatabaseSignInReviewTests
{
    private const string Password = "Fake-Value-1";

    private static SiteHygieneLiveService Service(FakeSqlHost sql) =>
        new(new ThrowingSession(ConfigMgrFailure.DriveNotConnected), sql.Runner, connection: () => new ConfigMgrConnection("MCM", "CM01"), runWithInput: sql.InputRunner);

    private static AppSettings Settings(string account = "SqlLogin", string user = "apd_reader", string server = "sql01", string provider = "CM01") => new()
    {
        SiteCode = "MCM",
        ProviderMachine = provider,
        DiscoverySqlServer = server,
        DiscoverySqlDatabase = "CM_MCM",
        SiteDatabaseSignIn = new SiteDatabaseSignInSettings { Account = account, UserName = user }
    };

    // ---- Encrypt the connection -----------------------------------------------------------------

    [Theory]
    [InlineData("SqlLogin", "apd_reader", true)]
    [InlineData("SignedInAccount", "", true)]
    [InlineData("SqlLogin", "apd_reader", false)]
    public async Task SiteHygieneLiveConnectsWithTheEncryptSettingOfTheSite(string account, string user, bool encrypt)
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(account, user);
        settings.SiteHygieneLive = new SiteHygieneLiveSettings { EncryptSql = encrypt };
        if (account != "SignedInAccount") SiteDatabaseCredentialStore.Store(settings, Password);
        var sql = new FakeSqlHost { Login = "apd_reader" };

        await Service(sql).TestSqlAsync(SiteHygieneLivePreferences.ToLiveSettings(settings), CancellationToken.None);

        var connection = Assert.Single(sql.Outputs.SelectMany(o => o.Split('\n')), l => l.StartsWith("#probe cs ", StringComparison.Ordinal));
        if (encrypt) Assert.Contains("Encrypt=True", connection);
        else Assert.DoesNotContain("Encrypt=", connection);
    }

    [Fact]
    public async Task TheSiteHygienePageRefreshesWithTheEncryptSettingOfTheSite()
    {
        var h = new SiteHygienePageHarness();
        h.Settings.DiscoverySqlServer = "CM01.contoso.com";
        h.Settings.DiscoverySqlDatabase = "CM_MCM";
        h.Settings.SiteHygieneLive = new SiteHygieneLiveSettings { EncryptSql = true };
        var vm = await h.OpenAsync();
        var sql = new FakeSqlHost();

        await Service(sql).TestSqlAsync(vm.CurrentLiveSettings(), CancellationToken.None);

        Assert.Contains("Encrypt=True", Assert.Single(sql.Outputs));
    }

    [Fact]
    public async Task ARefusedCertificateOfAnEncryptedLiveConnectionNamesTheTrustOptionAndKeepsTheServerText()
    {
        var sql = new FakeSqlHost { OnOpen = "throw 'The certificate chain was issued by an authority that is not trusted. TEXT-1234'" };
        var settings = LiveSettings.Default with { SqlServer = "CM01.contoso.com", SqlDatabase = "CM_MCM", EncryptSql = true };

        var message = await Service(sql).TestSqlAsync(settings, CancellationToken.None);

        Assert.Contains("Select Trust server certificate", message);
        Assert.DoesNotContain("TEXT-1234", message);
        Assert.DoesNotContain("TEXT-1234", Assert.Single(sql.Outputs));
    }

    // ---- an account kind that this version does not know ----------------------------------------

    [Theory]
    [InlineData("ManagedIdentity")]
    [InlineData("7")]
    public void AnUnknownAccountKindNeverConnectsWithTheSignedInAccount(string kind)
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(account: kind);

        var signIn = SiteDatabaseCredentialStore.SignInFor(settings);

        Assert.NotNull(signIn);
        var ex = Assert.Throws<DiscoveryException>(() => signIn.ReadPassword("sql01"));
        Assert.Contains(kind, ex.Message);
        Assert.Contains("account kind", ex.Message);
    }

    [Fact]
    public void ASaveKeepsAnUnknownAccountKindAndItsStoredPassword()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(account: "ManagedIdentity");
        settings.SiteDatabasePasswordsProtected = new Dictionary<string, string> { ["MCM"] = "AAAA" };
        var editor = new DiscoverySettingsEditor();
        editor.Load(settings);

        Assert.False(editor.UsesOtherAccount);
        Assert.Contains("ManagedIdentity", editor.AccountNote);
        var snapshot = editor.Snapshot(settings);
        editor.ApplyTo(settings);

        Assert.Equal("ManagedIdentity", snapshot.SiteDatabaseSignIn?.Account);
        Assert.Equal("ManagedIdentity", settings.SiteDatabaseSignIn?.Account);
        Assert.Equal("apd_reader", settings.SiteDatabaseSignIn?.UserName);
        Assert.Equal("AAAA", settings.SiteDatabasePasswordsProtected?["MCM"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoAccountKindIsTheSignedInAccount(string? kind)
    {
        using var scope = SiteContext.Scope(null);

        Assert.Null(SiteDatabaseCredentialStore.SignInFor(Settings(account: kind!)));
    }

    [Fact]
    public void AnAccountSelectedInPlaceOfAnUnknownKindReplacesIt()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(account: "ManagedIdentity");
        var editor = new DiscoverySettingsEditor();
        editor.Load(settings);

        editor.Account = nameof(SiteDatabaseAccountKind.SignedInAccount);
        editor.ApplyTo(settings);

        Assert.Null(settings.SiteDatabaseSignIn);
    }

    // ---- the password mask -----------------------------------------------------------------------

    [Theory]
    [InlineData("login")]
    [InlineData("password")]
    [InlineData("Server")]
    public async Task ACommonWordAsPasswordLeavesTheAdviceWholeAndTheServerTextIsNotShown(string password)
    {
        var detail = JsonSerializer.Serialize($"refused value {password} end");
        var discovery = new DiscoveryService((_, _) => throw new InvalidOperationException(), TimeProvider.System,
            runWithInput: (_, _, _) => Task.FromResult((0, "{\"t\":\"error\",\"stage\":\"sql\",\"numbers\":[18456],\"types\":[\"SqlException\"],\"detail\":" + detail + "}\n{\"t\":\"end\"}", "")));
        var signIn = new SiteDatabaseSignIn(SiteDatabaseAccountKind.SqlLogin, "apd_reader", () => password);
        var request = new DiscoveryRequest("MCM", "CM01", "sql01", "CM_MCM", [], [], []) { SignIn = signIn };

        var ex = await Assert.ThrowsAsync<DiscoveryException>(() => discovery.ScanAsync(request, CancellationToken.None));

        Assert.StartsWith("SQL Server on sql01 denied the SQL Server login apd_reader. Check the SQL Server login name and the password, and that SQL Server permits SQL Server authentication.", ex.Message);
        Assert.Contains("Server sql01, database CM_MCM.", ex.Message);
        Assert.DoesNotContain("refused value", ex.Message);
    }

    [Fact]
    public async Task ACommonWordAsPasswordDoesNotMaskTheAdviceOfSiteHygieneLive()
    {
        var sql = new FakeSqlHost { OnOpen = "throw 'Cannot generate SSPI context.'" };
        var settings = LiveSettings.Default with
        {
            SqlServer = "CM01.contoso.com",
            SqlDatabase = "CM_MCM",
            SignIn = new SiteDatabaseSignIn(SiteDatabaseAccountKind.SqlLogin, "apd_reader", () => "login")
        };

        var message = await Service(sql).TestSqlAsync(settings, CancellationToken.None);

        Assert.Contains("denied the SQL Server login apd_reader. Check the SQL Server login name", message);
        Assert.DoesNotContain("[redacted]", message);
    }

    [Fact]
    public async Task TheErrorOutputOfAScriptThatDidNotFinishIsNotInTheMessageAndSoNeitherIsThePassword()
    {
        var discovery = new DiscoveryService((_, _) => throw new InvalidOperationException(), TimeProvider.System,
            runWithInput: (_, _, _) => Task.FromResult((1, "", "bad line " + Password)));
        var request = new DiscoveryRequest("MCM", "CM01", "sql01", "CM_MCM", [], [], []) { SignIn = new SiteDatabaseSignIn(SiteDatabaseAccountKind.SqlLogin, "apd_reader", () => Password) };

        var ex = await Assert.ThrowsAsync<DiscoveryException>(() => discovery.ScanAsync(request, CancellationToken.None));

        Assert.DoesNotContain("bad line", ex.Message);
        Assert.Contains("(exit code 1)", ex.Message);
        Assert.DoesNotContain(Password, ex.ToString());
    }

    // ---- neither SQL Server nor SMS Provider -----------------------------------------------------

    [Fact]
    public void WithNoSqlServerAndNoSmsProviderAnotherAccountIsRefusedWithBothNames()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(server: "", provider: "");
        SiteDatabaseCredentialStore.Store(settings, Password);

        var ex = Assert.Throws<DiscoveryException>(() => SiteDatabaseCredentialStore.SignInFor(settings)!.ReadPassword("x"));

        Assert.Contains("Discovery SQL Server", ex.Message);
        Assert.Contains("SMS Provider host", ex.Message);
        Assert.False(SiteDatabaseCredentialStore.HasPassword(settings));
    }

    [Fact]
    public async Task DiscoverWithNoSqlServerAndNoSmsProviderStartsNothingForAnotherAccount()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(server: "", provider: "");
        SiteDatabaseCredentialStore.Store(settings, Password);
        var calls = 0;
        var drives = 0;
        var runner = new DiscoveryRunner(new CountingDiscovery(() => calls++), () => settings, _ => { },
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
            _ => { drives++; return Task.FromResult<IReadOnlyList<CmSiteDrive>>([new CmSiteDrive("MCM", "other.contoso.com")]); },
            launcherProvider: () => null);

        var scan = await runner.ScanAsync(CancellationToken.None);
        var test = await runner.TestConnectionAsync(settings, CancellationToken.None);

        Assert.Equal((0, 0), (calls, drives));
        Assert.All(new[] { scan, test }, o => Assert.Contains("SMS Provider host", o.Message));
    }

    [Fact]
    public void TheSettingsPageKeepsATypedPasswordThatASaveCannotStore()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(server: "", provider: "");
        var editor = new DiscoverySettingsEditor();
        editor.Load(settings);
        editor.Password = Password;

        Assert.Contains("SMS Provider host", editor.AccountNote);
        editor.ApplyTo(settings);
        editor.AfterSave(settings);
        Assert.Null(settings.SiteDatabasePasswordsProtected);
        Assert.Equal(Password, editor.Password);

        editor.ProviderMachine = "CM01";
        settings.ProviderMachine = "CM01";
        editor.ApplyTo(settings);
        editor.AfterSave(settings);
        Assert.Equal("", editor.Password);
        Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
    }

    private sealed class CountingDiscovery(Action count) : IDiscoveryService
    {
        public Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct)
        {
            count();
            return Task.FromResult(new DiscoveryResult([], "Discovered 0 apps."));
        }
    }
}
