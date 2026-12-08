using System.Text.Json;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Loads a shipped definition with the same options the discovery service
/// uses, so a test reads what the app reads.
/// </summary>
internal static class DefinitionFixture
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static AppDefinition Load(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Definitions", fileName);
        Assert.True(File.Exists(path), $"Definition not found: {path}");
        return JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidOperationException($"Definition deserialized to null: {fileName}");
    }

    /// <summary>
    /// The ProductName that the MSI of a definition carries (read from the shipped MSI on the lab, 2026-12-08), for a definition whose name
    /// takes {ProductName}: "Microsoft Azure PowerShell - December 2026", "KeePass 2.62" (the name holds the version) and
    /// "Microsoft ODBC Driver 18 for SQL Server". Any other definition: its Application, as the test always used.
    /// </summary>
    public static string MsiProductName(AppDefinition def, string version) => def.Application switch
    {
        "Azure PowerShell (Az module, x64)" => "Microsoft Azure PowerShell - December 2026",
        "KeePass" => "KeePass " + string.Join(".", version.Split('.').Take(2)),
        "Microsoft ODBC Driver 18 for SQL Server (x64)" => "Microsoft ODBC Driver 18 for SQL Server",
        _ => def.Application
    };

    /// <summary>The tokens of a stage with the real shapes of the payload: ProductVersion is the version with a fourth number.</summary>
    public static ApplicationPackagerEngine.Services.StageTokens StageTokensFor(AppDefinition def, string version) => new()
    {
        Version = version,
        ProductVersion = version + ".0",
        ProductName = MsiProductName(def, version)
    };
}
