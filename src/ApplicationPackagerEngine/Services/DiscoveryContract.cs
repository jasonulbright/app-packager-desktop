using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services;

/// <summary>One definition as Discover matches it. <see cref="Id"/> is the hidden-list key.</summary>
public sealed record DiscoveryPackager(string Id, string Vendor, string Application, string CMName,
                                       string ArpName, string? ArpVersion, string? ArpArch, IReadOnlyList<string>? EarlierNames = null);

/// <summary>Where Discover reads the inventory and the application names.</summary>
public enum DiscoverySourceKind
{
    SqlDatabase,
    AdminService
}

/// <summary>The stored text of <see cref="DiscoverySourceKind"/>. Text that is not a source name is the site database.</summary>
public static class DiscoverySources
{
    public const string SqlDatabase = nameof(DiscoverySourceKind.SqlDatabase);
    public const string AdminService = nameof(DiscoverySourceKind.AdminService);

    public static DiscoverySourceKind Parse(string? value) =>
        string.Equals(value?.Trim(), AdminService, StringComparison.OrdinalIgnoreCase) ? DiscoverySourceKind.AdminService : DiscoverySourceKind.SqlDatabase;

    public static string Normalize(string? value) => Parse(value).ToString();
}

/// <summary>
/// One scan. With the site database as the source, both overrides together skip the SMS Provider; otherwise the site definition
/// supplies what the overrides leave empty, and the database defaults to CM_&lt;SiteCode&gt;. With the administration service as the
/// source, only the provider name is used for the connection.
/// </summary>
public sealed record DiscoveryRequest(string SiteCode, string ProviderMachineName, string ServerOverride,
                                      string DatabaseOverride, IReadOnlyList<DiscoveryPackager> Packagers,
                                      IReadOnlyCollection<string> HiddenIds, IReadOnlyCollection<string> DismissedIds,
                                      int TimeoutSeconds = 600, bool Encrypt = false, bool TrustServerCertificate = false, bool TestOnly = false,
                                      bool IncludeManaged = false, DiscoverySourceKind Source = DiscoverySourceKind.SqlDatabase)
{
    /// <summary>The account of the site database connection; null is the signed-in account. The administration service does not use it.</summary>
    public SiteDatabaseSignIn? SignIn { get; init; }
}

/// <summary>
/// A packager whose application name and version appear in inventory. A scan without <see cref="DiscoveryRequest.IncludeManaged"/> leaves out a
/// packager that has a ConfigMgr Application.
/// </summary>
public sealed record DiscoveryCandidate(string Id, string CMName, string Vendor, string Application, bool InConfigMgr = false);

/// <summary>Candidates sorted by CMName and the one-line status. Discovery reads application names and versions only.</summary>
public sealed record DiscoveryResult(IReadOnlyList<DiscoveryCandidate> Candidates, string StatusText);

/// <summary>A scan failure. The message is plain text for the user: no stack trace, no raw exception text.</summary>
public sealed class DiscoveryException : Exception
{
    public DiscoveryException(string message) : base(message) { }
}

public interface IDiscoveryService
{
    /// <summary>
    /// Reads Add/Remove Programs inventory and ConfigMgr Application names from the source of
    /// the request and returns the candidates. Throws <see cref="DiscoveryException"/> on a
    /// failure and when the scan exceeds the request timeout;
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
    /// </summary>
    Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct);
}

public static class DiscoveryPackagers
{
    /// <summary>The Discover view of a definition; an empty CMName falls back to the application name.</summary>
    public static DiscoveryPackager From(AppDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var cmName = string.IsNullOrWhiteSpace(definition.CMName) ? definition.Application : definition.CMName;
        return new DiscoveryPackager(definition.Id, definition.Vendor, definition.Application, cmName.Trim(),
            definition.ArpName?.Trim() ?? "", Optional(definition.ArpVersion), Optional(definition.ArpArch)?.ToLowerInvariant(), definition.EarlierNames);
    }
}
