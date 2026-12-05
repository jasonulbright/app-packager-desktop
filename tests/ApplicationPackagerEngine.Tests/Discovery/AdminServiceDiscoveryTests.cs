using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests.Discovery;

public partial class AdminServiceDiscoveryTests
{
    private const string Host = "cm01.contoso.com";
    private const long First = 16_777_216;
    private const string SiteRead = "wmi/SMS_Identification?$select=ThisSiteCode";

    private static AdminServiceInventoryReader Reader(IAdminServiceClient client) => new(client, "MCM");

    private sealed record Title(long Id, string Name, string? Version, string Arch);

    /// <summary>The administration service as the reader sees it: it answers the application class and ranges of the two inventory classes.</summary>
    private sealed partial class FakeService : IAdminServiceClient, IDisposable
    {
        public string Provider => Host;
        public List<string> Queries { get; } = [];
        public List<Title> Titles { get; } = [];
        public List<string> Applications { get; } = ["Git 2.56.0 (x64)", "CMTrace Open"];
        /// <summary>An answer with more rows than this fails with <see cref="LargeFailure"/>.</summary>
        public int RowLimit { get; set; } = int.MaxValue;
        public Func<AdminServiceResponse> LargeFailure { get; set; } = () => new AdminServiceResponse(500, "");
        /// <summary>A range that holds this ID always fails.</summary>
        public long? Broken { get; set; }
        public Func<string, AdminServiceResponse?>? Override { get; set; }
        /// <summary>The site that the SMS Provider serves; null answers with no instance.</summary>
        public string? ServedSite { get; set; } = "MCM";
        public List<(string Class, long From, long Below)> Answered { get; } = [];
        public bool Disposed { get; private set; }

        [GeneratedRegex(@"^wmi/(?<class>SMS_G_System_ADD_REMOVE_PROGRAMS(_64)?)\?\$select=DisplayName,Version&\$filter=DisplayName ne '' and ResourceID ge (?<from>\d+)( and ResourceID lt (?<below>\d+))?(&\$top=(?<top>\d+))?$")]
        private static partial Regex InventoryShape();

        public Task<AdminServiceResponse> SendAsync(HttpMethod method, string relative, string? jsonBody, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Get, method);
            Assert.Null(jsonBody);
            var query = Uri.UnescapeDataString(relative);
            Queries.Add(query);
            if (Override?.Invoke(query) is { } fixedAnswer) return Task.FromResult(fixedAnswer);
            if (query == SiteRead)
                return Task.FromResult(Body(ServedSite is { } site ? [new Dictionary<string, object?> { ["ThisSiteCode"] = site }] : []));
            if (query.StartsWith("wmi/SMS_ApplicationLatest?", StringComparison.Ordinal))
                return Task.FromResult(Body(Applications.Select(a => new Dictionary<string, object?> { ["LocalizedDisplayName"] = a })));

            var match = InventoryShape().Match(query);
            Assert.True(match.Success, query);
            var className = match.Groups["class"].Value;
            var arch = className.EndsWith("_64", StringComparison.Ordinal) ? "x64" : "x86";
            var from = long.Parse(match.Groups["from"].Value, CultureInfo.InvariantCulture);
            var below = match.Groups["below"].Success ? long.Parse(match.Groups["below"].Value, CultureInfo.InvariantCulture) : 1L + uint.MaxValue;
            var rows = Titles.Where(t => t.Arch == arch && t.Id >= from && t.Id < below).ToList();
            if (Broken is { } broken && broken >= from && broken < below) return Task.FromResult(new AdminServiceResponse(500, ""));
            if (match.Groups["top"].Success) rows = rows.Take(int.Parse(match.Groups["top"].Value, CultureInfo.InvariantCulture)).ToList();
            if (rows.Count > RowLimit) return Task.FromResult(LargeFailure());
            Answered.Add((className, from, below));
            return Task.FromResult(Body(rows.Select(t => new Dictionary<string, object?> { ["DisplayName"] = t.Name, ["Version"] = t.Version })));
        }

        public static AdminServiceResponse Body(IEnumerable<Dictionary<string, object?>> items, string? nextLink = null)
        {
            var root = new Dictionary<string, object?> { ["value"] = items.ToList() };
            if (nextLink is not null) root["@odata.nextLink"] = nextLink;
            return new AdminServiceResponse(200, JsonSerializer.Serialize(root), "application/json");
        }

        public void Dispose() => Disposed = true;
    }

    private static readonly Title[] Lab =
    [
        new(First + 3, "7-Zip 26.03 (x64 edition)", "26.03.00.0", "x64"),
        new(First + 4, "7-Zip 26.03 (x64 edition)", "26.03.00.0", "x64"),
        new(First + 4, "7-Zip 26.03", "26.03", "x86"),
        new(First + 5, "Git", "2.56.0", "x64"),
        new(First + 9000, "grepWin x64", "2.1.1434", "x64"),
        new(2_046_820_353, "Notepad++", null, "x86"),
    ];

    private static readonly DiscoveryPackager[] Packagers =
    [
        new("7z", "7-Zip", "7-Zip (x64)", "7-Zip", "7-Zip [0-9]*", null, null),
        new("git", "Git", "Git for Windows (x64)", "Git", "Git", null, null),
        new("grep", "Stefans Tools", "grepWin (x64)", "grepWin", "grepWin*", null, "x64"),
        new("npp", "Notepad++", "Notepad++ (x86)", "Notepad++", "Notepad++*", null, "x86"),
        new("vlc", "VideoLAN", "VLC (x64)", "VLC media player", "VLC media player*", null, null),
    ];

    private static FakeService Fake(IEnumerable<Title>? titles = null)
    {
        var fake = new FakeService();
        fake.Titles.AddRange(titles ?? Lab);
        return fake;
    }

    private static DiscoveryService Service(FakeService fake, List<string>? providers = null) =>
        new((_, _) => throw new InvalidOperationException("The administration service path runs no script."), TimeProvider.System,
            provider => { providers?.Add(provider); return fake; });

    private static DiscoveryRequest Request(string provider = Host, bool testOnly = false) =>
        new("MCM", provider, "", "", Packagers, Packagers.Select(p => p.Id).ToArray(), [], TestOnly: testOnly, Source: DiscoverySourceKind.AdminService);

    [Fact]
    public async Task TheResultEqualsTheResultOfTheSameRowsFromTheSiteDatabase()
    {
        var lines = Lab.DistinctBy(t => (t.Name, t.Version, t.Arch))
            .Select(t => $"{{\"t\":\"row\",\"n\":{JsonSerializer.Serialize(t.Name)},\"v\":{JsonSerializer.Serialize(t.Version ?? "")},\"a\":\"{t.Arch}\"}}")
            .Append("{\"t\":\"summary\"}")
            .Concat(new FakeService().Applications.Select(a => $"{{\"t\":\"app\",\"n\":{JsonSerializer.Serialize(a)}}}"))
            .Append("{\"t\":\"end\"}");
        var sql = new DiscoveryService((_, _) => Task.FromResult((0, string.Join("\n", lines), "")), TimeProvider.System);
        var expected = await sql.ScanAsync(new DiscoveryRequest("MCM", Host, "sql01", "CM_MCM", Packagers, Packagers.Select(p => p.Id).ToArray(), []), CancellationToken.None);

        var fake = Fake();
        var providers = new List<string>();
        var actual = await Service(fake, providers).ScanAsync(Request(" " + Host + " "), CancellationToken.None);

        Assert.Equal(["7z", "grep", "npp"], actual.Candidates.Select(c => c.Id).Order());
        Assert.Equal(expected.Candidates, actual.Candidates);
        Assert.Equal(expected.StatusText, actual.StatusText);
        Assert.Equal([Host], providers);
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task TheSnapshotHoldsEachTitleOnceWithTheViewAsArchitecture()
    {
        var snapshot = await Reader(Fake()).ReadAsync(CancellationToken.None);
        Assert.Equal(
            Lab.Select(t => new InventoryRow(t.Name, t.Version ?? "", t.Arch)).Distinct().OrderBy(r => r.ToString(), StringComparer.Ordinal),
            snapshot.Rows.OrderBy(r => r.ToString(), StringComparer.Ordinal));
        Assert.Equal(["Git 2.56.0 (x64)", "CMTrace Open"], snapshot.Applications);
    }

    [Fact]
    public async Task QueriesSelectNamesAndVersionsOnlyAndNameResourceIdOnlyInFilterRanges()
    {
        var fake = Fake(Many(30_000));
        fake.RowLimit = 5_000;
        await Reader(fake).ReadAsync(CancellationToken.None);
        await Reader(fake).TestAsync(CancellationToken.None);

        Assert.NotEmpty(fake.Queries);
        foreach (var query in fake.Queries)
        {
            var select = Regex.Match(query, @"\$select=([^&]*)").Groups[1].Value;
            Assert.Equal(query == SiteRead ? "ThisSiteCode" : query.Contains("SMS_ApplicationLatest", StringComparison.Ordinal) ? "LocalizedDisplayName" : "DisplayName,Version", select);
            var withoutFilter = Regex.Replace(query, @"\$filter=[^&]*", "");
            Assert.DoesNotContain("ResourceID", withoutFilter, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("$count", query);
            Assert.DoesNotContain("$apply", query);
            Assert.DoesNotContain("$orderby", query);
            Assert.DoesNotContain("SMS_R_System", query);
        }
        Assert.Equal(SiteRead, fake.Queries[0]);
        Assert.Equal("wmi/SMS_ApplicationLatest?$select=LocalizedDisplayName&$filter=IsExpired eq false", fake.Queries[1]);
    }

    private static IEnumerable<Title> Many(int count) =>
        Enumerable.Range(0, count).Select(i => new Title(First + i / 3, "Product " + i.ToString(CultureInfo.InvariantCulture), "1.0", "x64"));

    [Fact]
    public async Task ALargeInventoryIsReadInRangesThatCoverEveryIdOnce()
    {
        var fake = Fake(Many(60_000).Append(new Title(uint.MaxValue, "Last", "9", "x64")).Append(new Title(5, "Low", "1", "x64")));
        fake.RowLimit = 2_000;
        var snapshot = await Reader(fake).ReadAsync(CancellationToken.None);

        Assert.Equal(60_002, snapshot.Rows.Count);
        foreach (var group in fake.Answered.GroupBy(a => a.Class))
        {
            long next = 0;
            foreach (var (_, from, below) in group)
            {
                Assert.Equal(next, from);
                next = below;
            }
            Assert.Equal(1L + uint.MaxValue, next);
        }
        Assert.DoesNotContain(fake.Queries, q => q.Contains("lt 4294967296", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFailedRangeIsHalved()
    {
        var fake = Fake([]);
        var failed = false;
        fake.Override = query =>
        {
            if (failed || !query.Contains($"ge {First} and ResourceID lt {First + 4096}", StringComparison.Ordinal)) return null;
            failed = true;
            return new AdminServiceResponse(500, "");
        };
        await Reader(fake).ReadAsync(CancellationToken.None);

        var at = fake.Queries.FindIndex(q => q.EndsWith($"ge {First} and ResourceID lt {First + 4096}", StringComparison.Ordinal));
        Assert.EndsWith($"ge {First} and ResourceID lt {First + 2048}", fake.Queries[at + 1]);
        // The half had no rows, so the next range starts where it ended and has the full width again.
        Assert.EndsWith($"ge {First + 2048} and ResourceID lt {First + 6144}", fake.Queries[at + 2]);
    }

    [Fact]
    public async Task ADenseRangeDoesNotGrowPastAWidthThatFailed()
    {
        var fake = Fake(Many(30_000));
        fake.RowLimit = 5_000;
        await Reader(fake).ReadAsync(CancellationToken.None);

        var dense = fake.Answered.Where(a => a.Class.EndsWith("_64", StringComparison.Ordinal) && a.From >= First && a.From < First + 10_000).ToList();
        Assert.NotEmpty(dense);
        Assert.All(dense, a => Assert.True(a.Below - a.From <= 2048, $"{a.From}..{a.Below}"));
    }

    public static TheoryData<string> SplitFailures => new() { "500", "503", "timeout", "toolarge" };

    private sealed class Throwing(Func<Exception> exception, IAdminServiceClient inner, Func<string, bool> when) : IAdminServiceClient
    {
        public string Provider => inner.Provider;
        public int Thrown { get; private set; }

        public Task<AdminServiceResponse> SendAsync(HttpMethod method, string relative, string? jsonBody, CancellationToken ct)
        {
            if (!when(Uri.UnescapeDataString(relative))) return inner.SendAsync(method, relative, jsonBody, ct);
            Thrown++;
            throw exception();
        }
    }

    [Theory]
    [MemberData(nameof(SplitFailures))]
    public async Task AProviderFailureATimeoutAndAnOversizedAnswerSplitTheRange(string kind)
    {
        var fake = Fake(Many(9_000));
        var wide = $"ge {First} and ResourceID lt {First + 4096}";
        IAdminServiceClient client = fake;
        if (kind is "500" or "503")
        {
            fake.RowLimit = 4_000;
            fake.LargeFailure = () => new AdminServiceResponse(int.Parse(kind, CultureInfo.InvariantCulture), "");
        }
        else
        {
            client = new Throwing(() => kind == "timeout"
                    ? new AdminServiceUnreachableException("The administration service did not answer within 30 seconds.", mayHaveReachedSite: true)
                    : new AdminServiceResponseTooLargeException(AdminServiceClient.TooLargeMessage),
                fake, q => q.EndsWith(wide, StringComparison.Ordinal));
        }
        var snapshot = await Reader(client).ReadAsync(CancellationToken.None);
        Assert.Equal(9_000, snapshot.Rows.Count);
    }

    [Fact]
    public async Task ARangeThatCannotBeReadEndsTheScanWithNoResult()
    {
        var fake = Fake();
        fake.Broken = First + 4;
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake).ScanAsync(Request(), CancellationToken.None));
        Assert.Contains("The scan has no result.", error.Message);
        Assert.Contains("HTTP 500", error.Message);
        Assert.Contains(Host, error.Message);
        Assert.Contains("SMSProv.log", error.Message);
        Assert.DoesNotContain((First + 4).ToString(CultureInfo.InvariantCulture), error.Message);
        Assert.EndsWith($"ge {First + 4} and ResourceID lt {First + 5}", fake.Queries[^1]);
        // Halving goes down one branch: the number of requests is bounded by the width of the ID.
        Assert.InRange(fake.Queries.Count, 3, 40);
    }

    [Theory]
    [InlineData(401, "was not accepted")]
    [InlineData(403, "security role")]
    [InlineData(404, "is the SMS Provider")]
    [InlineData(400, "AdminService.log")]
    public async Task ARefusedRequestEndsTheScanAtOnceAndNamesStatusHostAndCheck(int status, string check)
    {
        var fake = Fake();
        fake.Override = q => q.Contains("SMS_G_System", StringComparison.Ordinal) ? new AdminServiceResponse(status, "") : null;
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake).ScanAsync(Request(), CancellationToken.None));
        Assert.Contains($"HTTP {status}", error.Message);
        Assert.Contains($"https://{Host}/AdminService", error.Message);
        Assert.Contains(check, error.Message);
        Assert.Equal(3, fake.Queries.Count);
    }

    [Fact]
    public async Task AConnectionThatSentNothingEndsTheScanAtOnceWithTheCause()
    {
        var client = new Throwing(() => new AdminServiceUnreachableException("This computer does not trust the SMS Provider certificate.", mayHaveReachedSite: false),
            Fake(), q => q.Contains("SMS_G_System", StringComparison.Ordinal));
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Reader(client).ReadAsync(CancellationToken.None));
        Assert.Contains("gave no HTTP answer", error.Message);
        Assert.Contains(Host, error.Message);
        Assert.Contains("does not trust the SMS Provider certificate", error.Message);
        Assert.Equal(1, client.Thrown);
    }

    [Fact]
    public async Task ATimeoutOfTheFirstReadNamesTheHostAndWhatToCheck()
    {
        var client = new Throwing(() => new AdminServiceUnreachableException("The administration service did not answer within 30 seconds.", mayHaveReachedSite: true),
            Fake(), _ => true);
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Reader(client).TestAsync(CancellationToken.None));
        Assert.Contains($"https://{Host}/AdminService", error.Message);
        Assert.Contains("did not answer within 30 seconds", error.Message);
        Assert.Contains("SMS Provider host in Settings, ConfigMgr", error.Message);
        Assert.Contains("AdminService.log", error.Message);
        Assert.Equal(1, client.Thrown);
    }

    [Theory]
    [InlineData("<html>sign in</html>")]
    [InlineData("{\"error\":1}")]
    [InlineData("{\"value\":[1]}")]
    public async Task AnAnswerThatIsNotTheExpectedDataEndsTheScan(string body)
    {
        var fake = Fake();
        fake.Override = q => q.Contains("SMS_G_System", StringComparison.Ordinal) ? new AdminServiceResponse(200, body) : null;
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake).ScanAsync(Request(), CancellationToken.None));
        Assert.Contains("HTTP 200", error.Message);
        Assert.Contains(Host, error.Message);
    }

    [Fact]
    public async Task ANextPageOnTheSameHostIsReadAndAnotherAddressIsRefused()
    {
        static Dictionary<string, object?> App(string name) => new() { ["LocalizedDisplayName"] = name };
        var fake = Fake([]);
        fake.Override = q => q.Contains("$skiptoken", StringComparison.Ordinal) ? FakeService.Body([App("Second")])
            : q.Contains("SMS_ApplicationLatest", StringComparison.Ordinal)
                ? FakeService.Body([App("First")], $"https://{Host}/AdminService/wmi/SMS_ApplicationLatest?$select=LocalizedDisplayName&$skiptoken=1")
                : null;
        var snapshot = await Reader(fake).ReadAsync(CancellationToken.None);
        Assert.Equal(["First", "Second"], snapshot.Applications);

        fake.Override = q => q.Contains("SMS_ApplicationLatest", StringComparison.Ordinal) ? FakeService.Body([App("First")], "https://other.contoso.com/AdminService/wmi/x") : null;
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Reader(fake).ReadAsync(CancellationToken.None));
        Assert.Contains("different address", error.Message);
    }

    [Fact]
    public async Task NoRowsSaysThatTheRoleOrTheInventoryClassCanBeTheCause()
    {
        var result = await Service(Fake([])).ScanAsync(Request(), CancellationToken.None);
        Assert.Empty(result.Candidates);
        Assert.Contains("role of this account", result.StatusText);
        Assert.Contains(Host, result.StatusText);
    }

    [Fact]
    public async Task TestConnectionReadsOneItemOfEachClass()
    {
        var fake = Fake();
        var result = await Service(fake).ScanAsync(Request(testOnly: true), CancellationToken.None);
        Assert.Contains($"https://{Host}/AdminService", result.StatusText);
        Assert.Contains("serves site MCM", result.StatusText);
        Assert.Equal(4, fake.Queries.Count);
        Assert.Equal(SiteRead, fake.Queries[0]);
        Assert.All(fake.Queries.Skip(1), q => Assert.EndsWith("&$top=1", q));
        Assert.All(fake.Queries.Skip(2), q => Assert.Contains($"ResourceID ge {First} and ResourceID lt {First + 1}&", q));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProviderOfAnotherSiteEndsTheScanBeforeAnyInventoryIsRead(bool testOnly)
    {
        var fake = Fake();
        fake.ServedSite = "PS1";
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake).ScanAsync(Request(testOnly: testOnly), CancellationToken.None));
        Assert.Contains($"The SMS Provider {Host} serves site PS1, but the site code in the settings is MCM.", error.Message);
        Assert.Contains("The scan has no result.", error.Message);
        Assert.Equal([SiteRead], fake.Queries);
    }

    [Fact]
    public async Task AProviderThatNamesNoSiteEndsTheScan()
    {
        var fake = Fake();
        fake.ServedSite = null;
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake).ScanAsync(Request(), CancellationToken.None));
        Assert.Contains("did not name its site", error.Message);
        Assert.Contains(Host, error.Message);
        Assert.Equal([SiteRead], fake.Queries);
    }

    [Fact]
    public async Task TheSiteCodeOfTheSettingsMatchesWithoutCaseAndSpaces()
    {
        var result = await Service(Fake()).ScanAsync(Request() with { SiteCode = " mcm " }, CancellationToken.None);
        Assert.NotEmpty(result.Candidates);
    }

    [Theory]
    [InlineData("", "A site code is required")]
    [InlineData("MCM1", "is not three letters or digits")]
    public async Task AScanWithoutAUsableSiteCodeSendsNothing(string code, string expected)
    {
        var fake = Fake();
        var providers = new List<string>();
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(fake, providers).ScanAsync(Request() with { SiteCode = code }, CancellationToken.None));
        Assert.Contains(expected, error.Message);
        Assert.Empty(providers);
        Assert.Empty(fake.Queries);
    }

    [Fact]
    public async Task AScanWithoutAProviderSaysWhatToEnter()
    {
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Service(Fake()).ScanAsync(Request(provider: " "), CancellationToken.None));
        Assert.Contains("SMS Provider host", error.Message);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public List<Uri> Addresses { get; } = [];
        /// <summary>What replaces the empty answer for a query; null keeps it.</summary>
        public Func<string, HttpResponseMessage?>? Override { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Addresses.Add(request.RequestUri!);
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            if (Override?.Invoke(query) is { } answer) return Task.FromResult(answer);
            var body = request.RequestUri.AbsolutePath.EndsWith("/SMS_Identification", StringComparison.Ordinal)
                ? "{\"value\":[{\"ThisSiteCode\":\"MCM\"}]}"
                : "{\"value\":[]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>A response body whose connection breaks while it is read.</summary>
    private sealed class BrokenStream(IOException failure) : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw failure;
        public override int Read(Span<byte> buffer) => throw failure;
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromException<int>(failure);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromException<int>(failure);
    }

    public static TheoryData<bool> BodyFailures => new() { false, true };

    private static IOException BodyFailure(bool http) =>
        http ? new HttpIOException(HttpRequestError.ResponseEnded) : new IOException("The connection was reset.");

    [Theory]
    [MemberData(nameof(BodyFailures))]
    public async Task ABrokenResponseBodyIsAnUnreachableServiceThatMayHaveBeenReached(bool http)
    {
        var handler = new Handler { Override = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream(BodyFailure(http))) } };
        using var client = new AdminServiceClient(() => Host, handler: handler);
        var error = await Assert.ThrowsAsync<AdminServiceUnreachableException>(() => client.SendAsync(HttpMethod.Get, SiteRead, null, CancellationToken.None));
        Assert.True(error.MayHaveReachedSite);
        Assert.Contains("before the complete answer arrived", error.Message);
    }

    [Theory]
    [MemberData(nameof(BodyFailures))]
    public async Task ABrokenResponseBodySplitsTheRange(bool http)
    {
        var wide = $"ge {First} and ResourceID lt {First + 4096}";
        var handler = new Handler
        {
            Override = query => query.EndsWith(wide, StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream(BodyFailure(http))) }
                : null
        };
        using var client = new AdminServiceClient(() => Host, handler: handler);
        await Reader(client).ReadAsync(CancellationToken.None);
        Assert.Contains(handler.Addresses, a => Uri.UnescapeDataString(a.Query).EndsWith($"ge {First} and ResourceID lt {First + 2048}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AConnectTimeoutIsAConnectionThatSentNothing()
    {
        var handler = new Handler
        {
            Override = query => query.Contains("ResourceID", StringComparison.Ordinal)
                ? throw new TaskCanceledException("The operation was canceled.", new TimeoutException("A connection could not be established within the configured ConnectTimeout."))
                : null
        };
        using var client = new AdminServiceClient(() => Host, handler: handler);
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Reader(client).ReadAsync(CancellationToken.None));
        Assert.Contains("could not be reached: no connection within 15 seconds", error.Message);
        Assert.Contains("port 443", error.Message);
        Assert.DoesNotContain("did not answer within", error.Message);
        // The site read, the application read and one range: nothing is halved.
        Assert.Equal(3, handler.Addresses.Count);
    }

    [Fact]
    public async Task TheRealClientSendsTheQueriesToTheAdministrationServiceOverHttps()
    {
        var handler = new Handler();
        var service = new DiscoveryService((_, _) => throw new InvalidOperationException(), TimeProvider.System,
            provider => new AdminServiceClient(() => provider, handler: handler));
        await service.ScanAsync(Request(), CancellationToken.None);
        Assert.All(handler.Addresses, a => Assert.StartsWith($"https://{Host}/AdminService/wmi/", a.AbsoluteUri));
        Assert.Contains(handler.Addresses, a => Uri.UnescapeDataString(a.Query) == $"?$select=DisplayName,Version&$filter=DisplayName ne '' and ResourceID ge 0 and ResourceID lt {First}");
    }

    [Fact]
    public void TheSiteDatabaseIsTheDefaultSource()
    {
        Assert.Equal("SqlDatabase", new AppSettings().DiscoverySource);
        Assert.Equal(DiscoverySourceKind.SqlDatabase, new DiscoveryRequest("MCM", "", "", "", [], [], []).Source);
        Assert.Equal(DiscoverySourceKind.SqlDatabase, DiscoverySources.Parse(null));
        Assert.Equal(DiscoverySourceKind.SqlDatabase, DiscoverySources.Parse("something"));
        Assert.Equal(DiscoverySourceKind.AdminService, DiscoverySources.Parse(" adminservice "));
        var settings = new AppSettings { DiscoverySource = null! };
        DiscoveryPreferences.Normalize(settings);
        Assert.Equal("SqlDatabase", settings.DiscoverySource);
        Assert.Contains("DiscoverySource", SiteSettingsSplit.SiteKeys);
    }

    [Fact]
    public void TheSettingsPageFieldLoadsAndSavesTheSource()
    {
        var editor = new DiscoverySettingsEditor();
        editor.Load(new AppSettings { DiscoverySource = "AdminService", ProviderMachine = Host });
        Assert.Equal("AdminService", editor.Source);
        Assert.Equal("AdminService", editor.Snapshot(new AppSettings()).DiscoverySource);
        var target = new AppSettings();
        editor.ApplyTo(target);
        Assert.Equal("AdminService", target.DiscoverySource);
    }

    [Fact]
    public async Task TheRunnerSendsTheSourceAndTheProviderAlsoWhenBothSqlOverridesAreSet()
    {
        DiscoveryRequest? seen = null;
        var settings = new AppSettings
        {
            DiscoverySource = "AdminService", SiteCode = "MCM", ProviderMachine = "", DiscoverySqlServer = "sql01", DiscoverySqlDatabase = "CM_MCM",
            Systems = new SystemsInUse { ConfigMgr = true }
        };
        var runner = new DiscoveryRunner(new Capture(r => seen = r), () => settings, _ => { },
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
            _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([new CmSiteDrive("MCM", Host)]), () => null);
        await runner.ScanAsync(CancellationToken.None);
        Assert.Equal(DiscoverySourceKind.AdminService, seen!.Source);
        Assert.Equal(Host, seen.ProviderMachineName);

        await runner.TestConnectionAsync(settings, CancellationToken.None);
        Assert.True(seen.TestOnly);
        Assert.Equal(DiscoverySourceKind.AdminService, seen.Source);
    }

    [Theory]
    [InlineData("PS1", "other01.contoso.com", "")]
    [InlineData("MCM", Host, Host)]
    public async Task TheAdministrationServiceTakesOnlyTheCmSiteDriveOfTheSiteCode(string drive, string root, string expected)
    {
        var settings = new AppSettings { DiscoverySource = "AdminService", SiteCode = "MCM", Systems = new SystemsInUse { ConfigMgr = true } };
        var runner = new DiscoveryRunner(new Capture(_ => { }), () => settings, _ => { },
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
            _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([new CmSiteDrive(drive, root)]), () => null);
        Assert.Equal(expected, await runner.ResolveProviderNameAsync(settings, CancellationToken.None));
    }

    private sealed class Never : IDiscoveryService
    {
        public Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct) => new TaskCompletionSource<DiscoveryResult>().Task;
    }

    [Theory]
    [InlineData("AdminService", true)]
    [InlineData("SqlDatabase", false)]
    public async Task TheTimeLimitOfTheRunnerNamesTheAdministrationServiceAndWhatToCheck(string source, bool advice)
    {
        var settings = new AppSettings { DiscoverySource = source, SiteCode = "MCM", ProviderMachine = Host, Systems = new SystemsInUse { ConfigMgr = true } };
        var runner = new DiscoveryRunner(new Never(), () => settings, _ => { },
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
            _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([]), () => null, TimeSpan.FromMilliseconds(200));
        var outcome = await runner.ScanAsync(CancellationToken.None);
        Assert.False(outcome.Ok);
        Assert.Contains("did not finish within", outcome.Message);
        Assert.Equal(advice, outcome.Message.Contains($"The administration service on {Host} did not give the complete inventory", StringComparison.Ordinal));
        Assert.Equal(advice, outcome.Message.Contains("SMSProv.log", StringComparison.Ordinal));
    }

    [Fact]
    public void TheAdministrationServiceNeedsASiteCodeNotAProviderOrTheSqlOverrides()
    {
        var settings = new AppSettings { DiscoverySource = "AdminService", SiteCode = "", DiscoverySqlServer = "sql01", DiscoverySqlDatabase = "CM_MCM", Systems = new SystemsInUse { ConfigMgr = true } };
        var (enabled, tip) = DiscoveryRunner.Availability(settings);
        Assert.False(enabled);
        Assert.Contains("Set the site code", tip);
        settings.ProviderMachine = Host;
        Assert.False(DiscoveryRunner.Availability(settings).Enabled);
        settings.SiteCode = "MCM";
        Assert.True(DiscoveryRunner.Availability(settings).Enabled);
    }

    private sealed class Capture(Action<DiscoveryRequest> seen) : IDiscoveryService
    {
        public Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct)
        {
            seen(request);
            return Task.FromResult(new DiscoveryResult([], "ok"));
        }
    }
}
