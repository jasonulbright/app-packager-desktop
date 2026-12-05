using System.Globalization;
using System.Text.Json;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Reads the Discover inventory through the administration service of the SMS Provider: application names, and the display names and
/// versions of Add or Remove Programs. <c>ResourceID</c> stands only in <c>$filter</c> ranges. No query selects it, no answer property
/// beyond the name and the version is read, and no upper bound is read from the site.
/// A large read fails in the SMS Provider, also with <c>$top</c>, so the inventory is read in ranges. A range that fails is halved.
/// A range of one ID that fails ends the scan: there is no partial result.
/// </summary>
internal sealed class AdminServiceInventoryReader(IAdminServiceClient client, string siteCode)
{
    /// <summary>The first resource ID that ConfigMgr gives to a discovered resource. The IDs below it are read as one range.</summary>
    internal const long FirstResourceId = 16_777_216;

    /// <summary>The width of the first range at <see cref="FirstResourceId"/>.</summary>
    internal const long InitialWidth = 4096;

    /// <summary>An answer with fewer rows than this doubles the width of the next range.</summary>
    internal const int WidenBelowRows = 10_000;

    /// <summary>An answer with fewer rows than this lets the width pass a width that failed before.</summary>
    internal const int SparseBelowRows = 1_000;

    /// <summary>The most pages of one answer that are followed.</summary>
    internal const int MaximumPages = 1_000;

    /// <summary>One past the largest value of the unsigned 32-bit resource ID.</summary>
    private const long EndOfIds = 1L + uint.MaxValue;

    internal const string ApplicationClass = "SMS_ApplicationLatest";

    /// <summary>The class with the one instance that names the site of the SMS Provider.</summary>
    internal const string SiteClass = "SMS_Identification";

    internal const string SiteQuery = $"wmi/{SiteClass}?$select=ThisSiteCode";

    private static readonly (string Class, string Architecture)[] InventoryClasses =
    [
        ("SMS_G_System_ADD_REMOVE_PROGRAMS", "x86"),
        ("SMS_G_System_ADD_REMOVE_PROGRAMS_64", "x64"),
    ];

    private string Host => client.Provider;

    public string BaseUrl => $"https://{Host}/AdminService";

    internal static string ApplicationQuery(int? top = null) =>
        $"wmi/{ApplicationClass}?$select=LocalizedDisplayName&$filter={Uri.EscapeDataString("IsExpired eq false")}{Top(top)}";

    /// <summary>The query of one range of one inventory class. A null upper bound leaves the range open.</summary>
    internal static string InventoryQuery(string className, long from, long? below, int? top = null)
    {
        var filter = $"DisplayName ne '' and ResourceID ge {from.ToString(CultureInfo.InvariantCulture)}";
        if (below is { } bound) filter += $" and ResourceID lt {bound.ToString(CultureInfo.InvariantCulture)}";
        return $"wmi/{className}?$select=DisplayName,Version&$filter={Uri.EscapeDataString(filter)}{Top(top)}";
    }

    private static string Top(int? top) => top is { } n ? "&$top=" + n.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>The application names and the distinct titles of both inventory classes. Throws <see cref="DiscoveryException"/>.</summary>
    public async Task<InventorySnapshot> ReadAsync(CancellationToken ct)
    {
        // The site read comes first: it is small, it shows a wrong host, certificate or account before the ranges start,
        // and no inventory of another site is read.
        await VerifySiteAsync(ct).ConfigureAwait(false);
        var applications = await ReadApplicationsAsync(null, ct).ConfigureAwait(false);
        var rows = new List<InventoryRow>();
        var seen = new HashSet<InventoryRow>();
        foreach (var (className, architecture) in InventoryClasses)
        {
            await ReadSpanAsync(className, 0, FirstResourceId, FirstResourceId, Add, ct).ConfigureAwait(false);
            await ReadSpanAsync(className, FirstResourceId, EndOfIds, InitialWidth, Add, ct).ConfigureAwait(false);

            void Add(string name, string version)
            {
                var row = new InventoryRow(name, version, architecture);
                if (seen.Add(row)) rows.Add(row);
            }
        }
        return new InventorySnapshot(rows, applications);
    }

    /// <summary>The site, one application and at most one row of each inventory class for one resource ID.</summary>
    public async Task TestAsync(CancellationToken ct)
    {
        await VerifySiteAsync(ct).ConfigureAwait(false);
        await ReadApplicationsAsync(1, ct).ConfigureAwait(false);
        foreach (var (className, _) in InventoryClasses)
        {
            var query = InventoryQuery(className, FirstResourceId, FirstResourceId + 1, 1);
            var answer = await GetAsync(query, className, ct).ConfigureAwait(false);
            if (answer.Failure is { } failure) throw new DiscoveryException(failure);
        }
    }

    /// <summary>
    /// The SMS Provider must serve the configured site. The provider name can come from outside the settings of the site, and the
    /// inventory of another site must not become the result of this one.
    /// </summary>
    private async Task VerifySiteAsync(CancellationToken ct)
    {
        var answer = await GetAsync(SiteQuery, SiteClass, ct).ConfigureAwait(false);
        if (answer.Failure is { } failure) throw new DiscoveryException(failure);
        var served = answer.Items.Select(item => Text(item, "ThisSiteCode").Trim()).Where(code => code.Length > 0).ToList();
        if (served.Count == 1 && string.Equals(served[0], siteCode, StringComparison.OrdinalIgnoreCase)) return;
        throw new DiscoveryException(served.Count == 1
            ? $"The SMS Provider {Host} serves site {served[0]}, but the site code in the settings is {siteCode}. The scan has no result. Correct the SMS Provider host or the site code in Settings, ConfigMgr."
            : $"The administration service on {Host} did not name its site ({BaseUrl}, class {SiteClass}). The scan has no result. Check that the SMS Provider host in Settings, ConfigMgr is the SMS Provider of site {siteCode}, and that the account is an administrative user of ConfigMgr.");
    }

    private async Task<IReadOnlyList<string>> ReadApplicationsAsync(int? top, CancellationToken ct)
    {
        var answer = await GetAsync(ApplicationQuery(top), ApplicationClass, ct).ConfigureAwait(false);
        if (answer.Failure is { } failure) throw new DiscoveryException(failure);
        return answer.Items.Select(item => Text(item, "LocalizedDisplayName")).Where(name => name.Trim().Length > 0).ToList();
    }

    private async Task ReadSpanAsync(string className, long from, long end, long width, Action<string, string> add, CancellationToken ct)
    {
        var cursor = from;
        // The widest range that is tried after a failure, until a sparse answer shows that the dense part is over.
        var ceiling = long.MaxValue;
        while (cursor < end)
        {
            ct.ThrowIfCancellationRequested();
            var span = Math.Min(width, end - cursor);
            long? below = cursor + span >= EndOfIds ? null : cursor + span;
            var answer = await GetAsync(InventoryQuery(className, cursor, below), className, ct).ConfigureAwait(false);
            if (answer.Failure is { } failure)
            {
                if (!answer.CanSplit) throw new DiscoveryException(failure);
                if (span <= 1)
                    throw new DiscoveryException($"A part of the class {className} cannot be read, also in the smallest range. The scan has no result. {failure}");
                width = span / 2;
                ceiling = width;
                continue;
            }

            foreach (var item in answer.Items)
                add(Text(item, "DisplayName"), Text(item, "Version"));
            cursor += span;
            if (answer.Items.Count < SparseBelowRows) ceiling = long.MaxValue;
            if (answer.Items.Count < WidenBelowRows) width = Math.Min(span * 2, ceiling);
            else width = span;
        }
    }

    /// <summary>
    /// The items of one query, or the message of its failure. <see cref="Answer.CanSplit"/> is true when a smaller range can succeed:
    /// the provider failed, gave no answer in time, or sent more than the app reads.
    /// </summary>
    private sealed record Answer(IReadOnlyList<JsonElement> Items, string? Failure = null, bool CanSplit = false);

    private async Task<Answer> GetAsync(string query, string className, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        var next = query;
        for (var page = 0; page < MaximumPages; page++)
        {
            AdminServiceResponse response;
            try
            {
                response = await client.SendAsync(HttpMethod.Get, next, null, ct).ConfigureAwait(false);
            }
            catch (PivotsServiceException ex)
            {
                return Failed(ex.Message);
            }
            catch (AdminServiceUnreachableException ex)
            {
                // The client names what to check when nothing was sent; a timeout or a closed connection carries no such advice.
                var check = ex.MayHaveReachedSite ? " " + NoAnswerCheck : "";
                return Failed($"The administration service on {Host} gave no HTTP answer for {className} ({BaseUrl}). {ex.Message}{check}", ex.MayHaveReachedSite);
            }
            catch (AdminServiceResponseTooLargeException)
            {
                return Failed($"The administration service on {Host} sent more data for {className} than the app reads ({BaseUrl}). {NoAnswerCheck}", true);
            }

            if (response.Status is < 200 or > 299)
                return Failed(StatusMessage(response.Status, className), response.Status is 408 or >= 500);

            string? link;
            try
            {
                using var document = JsonDocument.Parse(response.Body);
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
                    return Failed(Unexpected(response.Status, className));
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) return Failed(Unexpected(response.Status, className));
                    items.Add(item.Clone());
                }
                link = Text(document.RootElement, "@odata.nextLink");
            }
            catch (JsonException)
            {
                return Failed(Unexpected(response.Status, className));
            }

            if (link.Length == 0) return new Answer(items);
            if (RelativeLink(link) is not { } relative)
                return Failed($"The administration service on {Host} gave a next page for {className} on a different address. The app does not follow it. Check the SMS Provider host in Settings, ConfigMgr: use the FQDN of the SMS Provider.");
            next = relative;
        }
        return Failed($"The administration service on {Host} gave more than {MaximumPages.ToString(CultureInfo.InvariantCulture)} pages for {className}.");
    }

    private const string NoAnswerCheck = "Check that the SMS Provider host in Settings, ConfigMgr is correct, and check the files AdminService.log and SMSProv.log of the SMS Provider.";

    private static Answer Failed(string message, bool canSplit = false) => new([], message, canSplit);

    /// <summary>A next-page link as a path below /AdminService/ of the same host, or null for any other address.</summary>
    private string? RelativeLink(string link)
    {
        if (!Uri.TryCreate(new Uri(BaseUrl + "/wmi/"), link, out var uri)) return null;
        const string root = "/AdminService/";
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.Equals(uri.Host, Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase)) return null;
        return uri.AbsolutePath.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? uri.PathAndQuery[root.Length..] : null;
    }

    private string Unexpected(int status, string className) =>
        $"The administration service on {Host} answered HTTP {status.ToString(CultureInfo.InvariantCulture)} for {className} with text that is not the expected data. Check that the SMS Provider host in Settings, ConfigMgr is the SMS Provider and that no other web server answers on port 443.";

    private string StatusMessage(int status, string className)
    {
        var check = status switch
        {
            401 => "The Windows account was not accepted. Run the app as a domain account on a domain-joined computer, and enter the FQDN of the SMS Provider.",
            403 => "The account is not allowed to read. Check that it is an administrative user of ConfigMgr with a security role that reads applications and inventory.",
            404 => "Check that the host is the SMS Provider, that the administration service runs, and that hardware inventory has this class.",
            >= 500 or 408 => "The SMS Provider could not complete the query. Check the files AdminService.log and SMSProv.log of the SMS Provider.",
            _ => "Check the file AdminService.log of the SMS Provider."
        };
        return $"The administration service on {Host} answered HTTP {status.ToString(CultureInfo.InvariantCulture)} for {className} ({BaseUrl}). {check}";
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
