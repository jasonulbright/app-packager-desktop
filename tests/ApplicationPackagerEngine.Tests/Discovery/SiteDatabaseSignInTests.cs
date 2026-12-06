using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Tests.SiteHygiene;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests.Discovery;

/// <summary>
/// The site database connection with another account (Q-186): the password goes to the child on standard input only,
/// a missing password stops before any connection, and the stored value is bound to the account and the SQL Server.
/// The script runs are the real scripts in Windows PowerShell with a stand-in SqlClient; no test opens a SQL connection.
/// </summary>
public sealed class SiteDatabaseSignInTests
{
    private const string Password = "Pa'ss \"w0rd\" $x ; ü&%";

    private static readonly IReadOnlySet<LiveView> SqlViews = new HashSet<LiveView> { LiveView.ClientHealth, LiveView.InactiveDevices };

    private static SiteDatabaseSignIn Sql(string? password = Password, string user = "apd_reader") =>
        new(SiteDatabaseAccountKind.SqlLogin, user, () => password);

    private static SiteDatabaseSignIn Windows(string? password = Password, string user = @"CONTOSO\reader") =>
        new(SiteDatabaseAccountKind.WindowsAccount, user, () => password);

    private static LiveSettings Live(SiteDatabaseSignIn? signIn) =>
        LiveSettings.Default with { SqlServer = "CM01.contoso.com", SqlDatabase = "CM_MCM", SignIn = signIn };

    private static SiteHygieneLiveService Service(FakeSqlHost sql) =>
        new(new ThrowingSession(ConfigMgrFailure.DriveNotConnected), sql.Runner, connection: () => new ConfigMgrConnection("MCM", "CM01"), runWithInput: sql.InputRunner);

    private static void AssertNoPassword(IEnumerable<string> texts)
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Password));
        foreach (var text in texts)
        {
            Assert.DoesNotContain(Password, text);
            Assert.DoesNotContain("w0rd", text);
            Assert.DoesNotContain(encoded, text);
        }
    }

    [Theory]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, @"CONTOSO\reader", true)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, "reader@contoso.com", true)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, "reader", false)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, @"\reader", false)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, @"CONTOSO\", false)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, "@contoso.com", false)]
    [InlineData(SiteDatabaseAccountKind.WindowsAccount, "", false)]
    [InlineData(SiteDatabaseAccountKind.SqlLogin, "apd_reader", true)]
    [InlineData(SiteDatabaseAccountKind.SqlLogin, " ", false)]
    [InlineData(SiteDatabaseAccountKind.SignedInAccount, "", true)]
    public void TheUserNameRules(SiteDatabaseAccountKind account, string user, bool valid) =>
        Assert.Equal(valid, SiteDatabaseAccounts.UserNameProblem(account, user) is null);

    [Fact]
    public void TheDefaultScriptsHoldNoSignInText()
    {
        var target = new DiscoveryDatabaseTarget("CM01", "CM_MCM");

        var discover = DiscoveryService.BuildInventoryScript(target, 600);
        var live = SiteHygieneLiveService.BuildSqlScript(target, 1, 14, trust: false, testOnly: true);

        foreach (var script in new[] { discover, live })
        {
            Assert.DoesNotContain("function Enter-SiteSignIn", script);
            Assert.DoesNotContain("$SiteSignInAccount =", script);
        }
    }

    [Fact]
    public void TheScriptNamesTheAccountAndNeverThePassword()
    {
        var target = new DiscoveryDatabaseTarget("CM01", "CM_MCM") { SignIn = Windows(user: @"CONTOSO\o'neil") };

        var script = DiscoveryService.BuildInventoryScript(target, 600);

        Assert.Contains("$SiteSignInAccount = 'Windows'", script);
        Assert.Contains(@"$SiteSignInUser = 'CONTOSO\o''neil'", script);
        Assert.Contains("function Enter-SiteSignIn", script);
        AssertNoPassword([script]);
    }

    [Fact]
    public async Task ASqlLoginGoesToTheConnectionAsACredentialFromStandardInput()
    {
        var sql = new FakeSqlHost { Login = "apd_reader" };

        var message = await Service(sql).TestSqlAsync(Live(Sql()), CancellationToken.None);

        Assert.Equal("Connected to CM_MCM on CM01.contoso.com. SQL Server saw the account apd_reader. The client health view holds 4 rows.", message);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes(Password)), Assert.Single(sql.Inputs));
        var output = Assert.Single(sql.Outputs);
        Assert.Contains($"#probe credential apd_reader {Password.Length}", output);
        Assert.Contains("Integrated Security=False", output);
        Assert.DoesNotContain("User ID", output);
        AssertNoPassword(sql.Scripts.Concat(sql.Outputs).Append(message));
    }

    [Fact]
    public async Task AWindowsAccountConnectsUnderItsImpersonatedToken()
    {
        var sql = new FakeSqlHost();

        var message = await Service(sql).TestSqlAsync(Live(Windows()), CancellationToken.None);

        Assert.Equal(@"Connected to CM_MCM on CM01.contoso.com. SQL Server saw the account CONTOSO\reader. The client health view holds 4 rows.", message);
        var output = Assert.Single(sql.Outputs);
        Assert.Contains("#probe impersonation Impersonation", output);
        Assert.Contains("Integrated Security=True", output);
        Assert.Contains("Pooling=False", output);
        Assert.DoesNotContain("#probe credential", output);
        AssertNoPassword(sql.Scripts.Concat(sql.Outputs).Append(message));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AServerThatAuthorizesTheSignedInAccountIsAFailure(bool ownName, bool ownSid)
    {
        var own = WindowsIdentity.GetCurrent();
        var sql = new FakeSqlHost();
        if (ownName) sql.Login = own.Name;
        if (ownSid)
        {
            var bytes = new byte[own.User!.BinaryLength];
            own.User.GetBinaryForm(bytes, 0);
            sql.LoginSid = "0x" + Convert.ToHexString(bytes);
        }

        var snapshot = await Service(sql).RefreshAsync(Live(Windows()), SqlViews, new Progress<string>(), CancellationToken.None);

        Assert.All(snapshot.Views.Values, view =>
        {
            Assert.True(view.Failed);
            Assert.Empty(view.Rows);
            Assert.Contains("saw the account " + sql.Login + ", not the Windows account", view.Message);
            Assert.Contains("Nothing was read.", view.Message);
        });
        Assert.DoesNotContain("#probe text", Assert.Single(sql.Outputs));
    }

    [Fact]
    public async Task AFailedOpenNamesTheAccountAndHidesAPasswordInTheErrorText()
    {
        var sql = new FakeSqlHost { OnOpen = "throw 'rejected'" };

        var message = await Service(sql).TestSqlAsync(Live(Sql()), CancellationToken.None);

        Assert.Contains("CM01.contoso.com", message);
        AssertNoPassword([message]);
    }

    [Fact]
    public async Task AMissingPasswordStartsNoProcessAndNeverUsesTheSignedInAccount()
    {
        var sql = new FakeSqlHost();
        var service = Service(sql);

        var message = await service.TestSqlAsync(Live(Sql(password: null)), CancellationToken.None);
        var snapshot = await service.RefreshAsync(Live(Windows(password: "")), SqlViews, new Progress<string>(), CancellationToken.None);

        Assert.StartsWith("No password is stored for the SQL Server login apd_reader on SQL Server CM01.contoso.com.", message);
        Assert.All(snapshot.Views.Values, view => Assert.StartsWith(@"No password is stored for the Windows account CONTOSO\reader", view.Message));
        Assert.Empty(sql.Scripts);

        var started = 0;
        var discovery = new DiscoveryService((_, _) => { started++; return Task.FromResult((0, "", "")); }, TimeProvider.System,
            runWithInput: (_, _, _) => { started++; return Task.FromResult((0, "", "")); });
        var request = new DiscoveryRequest("MCM", "CM01", "CM01", "CM_MCM", [], [], []) { SignIn = Sql(password: null) };
        await Assert.ThrowsAsync<DiscoveryException>(() => discovery.ScanAsync(request, CancellationToken.None));
        Assert.Equal(0, started);
    }

    [Fact]
    public async Task ADiscoverTestSendsThePasswordOnStandardInputAndNamesTheLogin()
    {
        var inputs = new List<string>();
        var discovery = new DiscoveryService((_, _) => throw new InvalidOperationException("no run without input"), TimeProvider.System,
            runWithInput: (_, input, _) =>
            {
                inputs.Add(input);
                return Task.FromResult((0, "{\"t\":\"login\",\"n\":\"apd_reader\"}\n{\"t\":\"summary\"}\n{\"t\":\"end\"}", ""));
            });
        var request = new DiscoveryRequest("MCM", "CM01", "sql01", "CM_MCM", [], [], [], TestOnly: true) { SignIn = Sql() };

        var result = await discovery.ScanAsync(request, CancellationToken.None);

        Assert.Equal("Connected to SQL Server sql01, database CM_MCM. SQL Server saw the account apd_reader. The account can read the inventory views.", result.StatusText);
        Assert.Equal(Password, Encoding.UTF8.GetString(Convert.FromBase64String(Assert.Single(inputs))));
    }

    [Fact]
    public async Task APasswordThatComesBackFromTheChildDoesNotReachTheMessage()
    {
        var detail = JsonSerializer.Serialize("bad value " + Password);
        var discovery = new DiscoveryService((_, _) => throw new InvalidOperationException(), TimeProvider.System,
            runWithInput: (_, input, _) => Task.FromResult((0, "{\"t\":\"error\",\"stage\":\"sql\",\"numbers\":[18456],\"types\":[\"SqlException\"],\"detail\":" + detail + "}\n{\"t\":\"end\"}", input)));
        var request = new DiscoveryRequest("MCM", "CM01", "sql01", "CM_MCM", [], [], []) { SignIn = Sql() };

        var ex = await Assert.ThrowsAsync<DiscoveryException>(() => discovery.ScanAsync(request, CancellationToken.None));

        Assert.StartsWith("SQL Server on sql01 denied the SQL Server login apd_reader.", ex.Message);
        Assert.Contains("[redacted]", ex.Message);
        AssertNoPassword([ex.Message, ex.ToString()]);
    }

    [Theory]
    [InlineData("{\"t\":\"error\",\"stage\":\"signin\",\"reason\":\"logon\",\"code\":1326,\"detail\":\"The user name or password is incorrect\"}", "Windows did not accept the sign-in of the Windows account CONTOSO\\reader (Windows error 1326: The user name or password is incorrect).")]
    [InlineData("{\"t\":\"error\",\"stage\":\"signin\",\"reason\":\"read\"}", "The script did not receive the password of the Windows account CONTOSO\\reader.")]
    [InlineData("{\"t\":\"error\",\"stage\":\"sql\",\"numbers\":[18452]}", "The sign-in of the Windows account CONTOSO\\reader to SQL Server sql01 failed.")]
    [InlineData("{\"t\":\"error\",\"stage\":\"sql\",\"numbers\":[229]}", "The Windows account CONTOSO\\reader cannot read the inventory views in CM_MCM on sql01.")]
    public void TheMessagesNameTheAccount(string line, string start)
    {
        var target = new DiscoveryDatabaseTarget("sql01", "CM_MCM") { SignIn = Windows() };

        var message = DiscoveryService.SqlMessage(JsonDocument.Parse(line).RootElement, target, 60);

        Assert.StartsWith(start, message);
    }

    // ---- the stored password -------------------------------------------------------------------

    private static AppSettings Settings(string account = "SqlLogin", string user = "apd_reader", string server = "sql01", string provider = "CM01", string site = "MCM") => new()
    {
        SiteCode = site,
        ProviderMachine = provider,
        DiscoverySqlServer = server,
        SiteDatabaseSignIn = new SiteDatabaseSignInSettings { Account = account, UserName = user }
    };

    [Fact]
    public void TheStoredPasswordIsProtectedAndComesBackUntrimmed()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings();

        SiteDatabaseCredentialStore.Store(settings, " " + Password + " ");

        var json = JsonSerializer.Serialize(settings);
        AssertNoPassword([json]);
        var signIn = SiteDatabaseCredentialStore.SignInFor(settings)!;
        Assert.Equal(" " + Password + " ", signIn.ReadPassword("sql01"));
        Assert.DoesNotContain("w0rd", signIn.ToString());
        Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
    }

    [Theory]
    [InlineData("SqlLogin", "apd_reader", "otherserver", "CM01", "MCM")]
    [InlineData("SqlLogin", "sa", "sql01", "CM01", "MCM")]
    [InlineData("WindowsAccount", "apd_reader", "sql01", "CM01", "MCM")]
    [InlineData("SqlLogin", "apd_reader", "sql01", "CM01", "XYZ")]
    [InlineData("SqlLogin", "apd_reader", "", "CM01", "MCM")]
    public void AStoredPasswordFitsOneAccountAndOneServerOnly(string account, string user, string server, string provider, string site)
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings();
        SiteDatabaseCredentialStore.Store(settings, Password);
        var changed = Settings(account, user, server, provider, site);
        changed.SiteDatabasePasswordsProtected = settings.SiteDatabasePasswordsProtected;

        Assert.False(SiteDatabaseCredentialStore.HasPassword(changed));
        Assert.Throws<DiscoveryException>(() => SiteDatabaseCredentialStore.SignInFor(changed)!.ReadPassword("x"));
    }

    [Fact]
    public void WithAnEmptyServerTheStoredPasswordFitsOneSmsProvider()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings(server: "");
        SiteDatabaseCredentialStore.Store(settings, Password);
        var changed = Settings(server: "", provider: "other");
        changed.SiteDatabasePasswordsProtected = settings.SiteDatabasePasswordsProtected;

        Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
        Assert.False(SiteDatabaseCredentialStore.HasPassword(changed));
    }

    [Fact]
    public void AServerTypedOnTheSiteHygienePageDoesNotGetTheStoredPassword()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings();
        SiteDatabaseCredentialStore.Store(settings, Password);

        Assert.Equal(Password, SiteDatabaseCredentialStore.SignInFor(settings, "SQL01")!.ReadPassword("SQL01"));
        Assert.Throws<DiscoveryException>(() => SiteDatabaseCredentialStore.SignInFor(settings, "sql02")!.ReadPassword("sql02"));
    }

    [Fact]
    public void EachSiteFolderHasItsOwnStoredPassword()
    {
        var settings = Settings();
        using (SiteContext.Scope("MCM")) SiteDatabaseCredentialStore.Store(settings, Password);
        using (SiteContext.Scope("MCM~2"))
        {
            Assert.False(SiteDatabaseCredentialStore.HasPassword(settings));
            SiteDatabaseCredentialStore.Store(settings, "second-value");
            SiteDatabaseCredentialStore.Remove(settings);
        }
        using (SiteContext.Scope("MCM")) Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
    }

    [Fact]
    public void APasswordStoredBeforeThePerSiteLayoutStaysWithTheFirstSiteFolder()
    {
        var settings = Settings(site: "mcm");
        using (SiteContext.Scope(null)) SiteDatabaseCredentialStore.Store(settings, Password);

        Assert.Equal("MCM", Assert.Single(settings.SiteDatabasePasswordsProtected!).Key);
        using (SiteContext.Scope("MCM")) Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
        using (SiteContext.Scope("MCM~2"))
        {
            SiteDatabaseCredentialStore.Remove(settings);
            Assert.False(SiteDatabaseCredentialStore.HasPassword(settings));
        }
        using (SiteContext.Scope("MCM")) Assert.True(SiteDatabaseCredentialStore.HasPassword(settings));
    }

    [Fact]
    public void TheSignedInAccountIsNoSignInAndWritesNothing()
    {
        using var scope = SiteContext.Scope(null);
        var settings = new AppSettings { SiteCode = "MCM" };

        Assert.Null(SiteDatabaseCredentialStore.SignInFor(settings));
        Assert.Null(SiteHygieneLivePreferences.ToLiveSettings(settings).SignIn);
        var json = JsonSerializer.Serialize(settings);
        Assert.DoesNotContain("SiteDatabaseSignIn", json);
        Assert.DoesNotContain("SiteDatabasePasswordsProtected", json);
    }

    [Fact]
    public void TheSplitKeepsTheAccountInTheSiteFileAndThePasswordInTheGlobalFile()
    {
        using var scope = SiteContext.Scope(null);
        var settings = Settings();
        SiteDatabaseCredentialStore.Store(settings, Password);
        var node = JsonSerializer.SerializeToNode(settings)!.AsObject();

        var split = SiteSettingsSplit.Split(node, null, null);

        Assert.True(split.Site.ContainsKey("SiteDatabaseSignIn"));
        Assert.False(split.Site.ContainsKey("SiteDatabasePasswordsProtected"));
        Assert.True(split.Global.ContainsKey("SiteDatabasePasswordsProtected"));
        Assert.False(split.Global.ContainsKey("SiteDatabaseSignIn"));
    }
}
