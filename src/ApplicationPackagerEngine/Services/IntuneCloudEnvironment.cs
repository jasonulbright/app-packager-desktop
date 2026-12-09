namespace ApplicationPackagerEngine.Services;

/// <summary>The Entra authority and Microsoft Graph roots for one Intune tenant cloud.</summary>
public sealed record IntuneCloudEndpointSet(
    string Cloud,
    string Authority,
    string GraphV1,
    string GraphBeta,
    string GraphScope);

/// <summary>Supported Microsoft cloud environments for Intune publishing.</summary>
public static class IntuneCloudEnvironment
{
    public const string Commercial = "Commercial";
    public const string UsGov = "USGov";
    public const string UsGovDod = "USGovDoD";

    public static IReadOnlyList<string> Choices { get; } = [Commercial, UsGov, UsGovDod];
    public static IReadOnlyList<string> DisplayChoices { get; } = [Commercial, "GCC High", "DoD"];

    public static string DisplayName(string? cloud) => Normalize(cloud) switch
    {
        UsGov => "GCC High",
        UsGovDod => "DoD",
        _ => Commercial
    };

    public static string Normalize(string? cloud) => cloud?.Trim().ToUpperInvariant() switch
    {
        "USGOV" => UsGov,
        "GCC HIGH" => UsGov,
        "USGOVDOD" => UsGovDod,
        "DOD" => UsGovDod,
        _ => Commercial
    };

    public static bool IsSupported(string? cloud) => cloud?.Trim().ToUpperInvariant() is
        "COMMERCIAL" or "USGOV" or "USGOVDOD" or "GCC HIGH" or "DOD";

    public static IntuneCloudEndpointSet Resolve(string? cloud)
    {
        var normalized = Normalize(cloud);
        var (authority, graph) = normalized switch
        {
            UsGov => ("https://login.microsoftonline.us", "https://graph.microsoft.us"),
            UsGovDod => ("https://login.microsoftonline.us", "https://dod-graph.microsoft.us"),
            _ => ("https://login.microsoftonline.com", "https://graph.microsoft.com")
        };

        return new IntuneCloudEndpointSet(normalized, authority, $"{graph}/v1.0", $"{graph}/beta", $"{graph}/.default");
    }
}
