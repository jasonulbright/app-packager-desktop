using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The ConfigurationManager module reports "A drive with the name ... already exists" for a second saved console connection
/// to one site. The generated preamble runs in Windows PowerShell against stand-ins that give that answer.
/// </summary>
public sealed class ConfigMgrModuleImportTests
{
    private const string DuplicateDrive = "Write-Error \"A drive with the name 'MCM' already exists.\"";

    private static async Task<(int ExitCode, string StdOut, string StdErr)> Run(string? provider, string driveRoot, bool loads)
    {
        var standIns = $$"""
            $env:SMS_ADMIN_UI_PATH = $env:TEMP
            function Import-Module { [CmdletBinding()] param($Name) {{DuplicateDrive}} }
            function Get-Command { [CmdletBinding()] param($Name) {{(loads ? "$Name" : "")}} }
            function Get-PSDrive { [CmdletBinding()] param($Name) [pscustomobject]@{ Name = $Name; Root = '{{driveRoot}}' } }
            function Remove-PSDrive { [CmdletBinding()] param($Name, [switch]$Force) Write-Host "REMOVED $Name" }
            function New-PSDrive {
                [CmdletBinding()] param($Name, $PSProvider, $Root)
                if (-not $global:OffSiteDrive) { throw 'The drive root is not valid.' }
                Write-Host "CREATED $Name $Root"
            }
            function Get-CMSite { [CmdletBinding()] param($SiteCode) [pscustomobject]@{ SiteCode = $SiteCode } }
            function Set-Location { param($Path, $LiteralPath) if ($LiteralPath -eq $env:SystemRoot) { $global:OffSiteDrive = $true } }
            function Start-CMContentDistribution { [CmdletBinding()] param($ApplicationName, $DistributionPointGroupName) Write-Host 'DISTRIBUTED' }
            """;
        var script = MecmTarget.BuildDistributionScript("Test App", "MCM", "All DPs", provider);
        if (!string.IsNullOrEmpty(provider)) script = SiteProviderHostTests.WithStandInResolver(script);
        var result = await WindowsPowerShellHost.RunAsync(
            standIns + Environment.NewLine + SiteProviderHostTests.ResolverStandIn + Environment.NewLine + script, null, default);
        return (result.ExitCode, result.StdOut, result.StdErr);
    }

    [Theory]
    [InlineData(null, "CM01.contoso.com")]
    [InlineData("CM01", "CM01.contoso.com")]
    [InlineData("cm01.contoso.com", "CM01")]
    public async Task ADriveSetupErrorOfTheModuleDoesNotStopThePublishAndTheDriveOfTheProviderIsKept(string? provider, string root)
    {
        var run = await Run(provider, root, loads: true);

        Assert.True(run.ExitCode == 0, run.StdErr);
        Assert.Contains("DISTRIBUTED", run.StdOut);
        Assert.DoesNotContain("REMOVED", run.StdOut);
        Assert.DoesNotContain("CREATED", run.StdOut);
    }

    [Fact]
    public async Task ADriveOfAnotherHostIsReplacedByOneAtTheConfiguredProvider()
    {
        var run = await Run("cm02.contoso.com", "CM01.contoso.com", loads: true);

        Assert.True(run.ExitCode == 0, run.StdErr);
        Assert.Contains("REMOVED MCM", run.StdOut);
        Assert.Contains("CREATED MCM cm02.contoso.com", run.StdOut);
    }

    [Theory]
    [InlineData("CM01", "CM01.fabrikam.com")]
    [InlineData("cm01.fabrikam.com", "CM01")]
    [InlineData("CM02", "CM02.contoso.com")]
    public async Task ADriveOfTheSameShortNameThatDnsDoesNotConfirmIsReplaced(string provider, string root)
    {
        var run = await Run(provider, root, loads: true);

        Assert.True(run.ExitCode == 0, run.StdErr);
        Assert.Contains("REMOVED MCM", run.StdOut);
        Assert.Contains($"CREATED MCM {provider}", run.StdOut);
    }

    [Fact]
    public async Task AModuleThatDidNotLoadStopsThePublishWithItsOwnError()
    {
        var run = await Run(null, "CM01", loads: false);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("module did not load", run.StdErr);
        Assert.DoesNotContain("DISTRIBUTED", run.StdOut);
    }

    [Fact]
    public void NoGeneratedOrShippedScriptStopsOnTheModuleImport()
    {
        var assembly = typeof(MecmTarget).Assembly;
        var scripts = assembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(".ps1", StringComparison.Ordinal))
            .Select(n => new StreamReader(assembly.GetManifestResourceStream(n)!).ReadToEnd())
            .Append(MecmTarget.BuildDistributionScript("Test App", "MCM", "All DPs", null))
            .Append(MecmQueryService.QueryScript)
            .Append(DiscoveryRunner.DriveScript);
        var imports = scripts.SelectMany(s => s.Split('\n'))
            .Where(l => l.Contains("Import-Module", StringComparison.Ordinal)
                && (l.Contains("ConfigurationManager", StringComparison.Ordinal) || l.Contains("$cmModule", StringComparison.Ordinal) || l.Contains("$modulePath", StringComparison.Ordinal)))
            .ToList();

        Assert.True(imports.Count >= 22, $"{imports.Count} imports found");
        Assert.All(imports, l => Assert.Contains("-ErrorAction SilentlyContinue", l));
    }
}
