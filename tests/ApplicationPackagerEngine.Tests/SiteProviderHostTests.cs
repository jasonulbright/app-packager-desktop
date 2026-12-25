using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A short and a full SMS Provider name are one host only when DNS confirms it. The shipped functions run in Windows
/// PowerShell against stand-ins for the name resolution and the drive cmdlets.
/// </summary>
public sealed class SiteProviderHostTests
{
    private const string Resolver = "[System.Net.Dns]::GetHostEntry($Name).HostName";

    // DNS knows CM01 as a host of contoso.com. It does not know any other short name.
    internal const string ResolverStandIn =
        "function Resolve-StandInName { param([string]$Name) if ($Name -eq 'CM01') { 'CM01.contoso.com.' } else { throw \"No such host is known: $Name\" } }";

    internal static string WithStandInResolver(string script)
    {
        Assert.Contains(Resolver, script);
        return script.Replace(Resolver, "Resolve-StandInName $Name");
    }

    private static async Task<string> Run(string script)
    {
        var result = await PowerShellChild.RunAsync(script);
        Assert.True(result.ExitCode == 0, result.StdErr);
        return result.StdOut + result.StdErr;
    }

    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    private static IReadOnlyList<(string Name, string Text)> Resources(string part) =>
        typeof(SiteDriveCheck).Assembly.GetManifestResourceNames()
            .Where(n => n.Contains(part, StringComparison.Ordinal) && n.EndsWith(".ps1", StringComparison.Ordinal))
            .Select(n => (n, Lf(new StreamReader(typeof(SiteDriveCheck).Assembly.GetManifestResourceStream(n)!).ReadToEnd())))
            .ToList();

    private static IReadOnlyList<(string Name, string Text)> Builders() => Resources(".Compliance.Catalog.Builders.");

    private const string CompareFunctionName = "Test-SameProviderHost";

    /// <summary>The names of the embedded scripts that name the function that compares two provider names.</summary>
    private static IEnumerable<string> ComparingScripts(string part) =>
        Resources(part).Where(s => s.Text.Contains(CompareFunctionName, StringComparison.Ordinal)).Select(s => s.Name).Order(StringComparer.Ordinal);

    private static IReadOnlyList<(string Name, string Text)> SiteHygieneChecks() =>
        Resources(".SiteHygiene.Scripts.").Where(s => s.Text.Contains("function Test-SessionConnection {", StringComparison.Ordinal)).ToList();

    private static string BuilderDriveFunctions(string builder)
    {
        var start = builder.IndexOf("function Resolve-ProviderHostName {", StringComparison.Ordinal);
        var end = builder.IndexOf("\n$script:ReplacedSiteDrive = $null\ntry {", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The builder has no drive functions.");
        return builder[start..end];
    }

    [Theory]
    [InlineData("CM01", "cm01", "True")]
    [InlineData("CM01.contoso.com.", @"cm01.contoso.com\", "True")]
    [InlineData("CM01", "CM01.contoso.com", "True")]
    [InlineData("CM01.contoso.com", "CM01", "True")]
    [InlineData("CM01", "CM01.fabrikam.com", "False")]
    [InlineData("CM01.fabrikam.com", "CM01", "False")]
    [InlineData("CM02", "CM02.contoso.com", "False")]
    [InlineData("CM01.contoso.com", "CM01.fabrikam.com", "False")]
    [InlineData("CM01", "CM02", "False")]
    [InlineData("CM01", "CM02.contoso.com", "False")]
    public async Task TwoNamesAreOneHostOnlyWhenTheTextOrDnsSaysSo(string left, string right, string same)
    {
        var output = await Run(WithStandInResolver(SiteDriveCheck.SameProviderHostFunction) + "\n" + ResolverStandIn
            + $"\nTest-SameProviderHost -Left '{left}' -Right '{right}'");

        Assert.Equal(same, output.Trim());
    }

    [Fact]
    public async Task AShortNameThatTheRealResolverDoesNotKnowIsAnotherHost()
    {
        var name = "ap" + Guid.NewGuid().ToString("N")[..10];

        var output = await Run(SiteDriveCheck.SameProviderHostFunction + $"\nTest-SameProviderHost -Left '{name}' -Right '{name}.invalid'");

        Assert.Equal("False", output.Trim());
    }

    [Fact]
    public void EveryScriptThatComparesProviderNamesHoldsTheSharedFunctions()
    {
        var shared = Lf(SiteDriveCheck.SameProviderHostFunction);
        var builders = Builders();
        // One builder for each catalog entry file. A count of zero on both sides would prove nothing.
        var entryFiles = typeof(CatalogService).Assembly.GetManifestResourceNames()
            .Count(n => n.StartsWith(CatalogService.EntryPrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal));
        Assert.True(entryFiles > 0, "The engine assembly embeds no catalog entry.");
        Assert.Equal(entryFiles, builders.Count);
        var drive = BuilderDriveFunctions(builders[0].Text);

        Assert.All(builders, b =>
        {
            Assert.Contains(shared, b.Text);
            Assert.Equal(drive, BuilderDriveFunctions(b.Text));
            Assert.Contains("try { Enter-BuilderSiteDrive -Code $SiteCode -Server $SiteServer }", b.Text);
            Assert.Contains("    Exit-BuilderSiteDrive -Code $SiteCode -Location $OriginalLocation\n}", b.Text);
        });
        Assert.Single(Resources(".ConfigMgrSessionHost."));
        Assert.NotEmpty(SiteHygieneChecks());
        var others = Resources(".ConfigMgrSessionHost.").Concat(SiteHygieneChecks()).ToList();
        // No embedded script names the function and is outside the check.
        Assert.Equal(ComparingScripts(".ps1"), builders.Concat(others).Select(s => s.Name).Order(StringComparer.Ordinal));
        Assert.All(others, s => Assert.Contains(shared, s.Text));
        Assert.Contains(shared, Lf(MecmQueryService.QueryScript));
    }

    [Theory]
    [InlineData("CM01", "CM01.contoso.com", "True")]
    [InlineData("CM01", "CM01.fabrikam.com", "False")]
    [InlineData("CM01.contoso.com", "CM01", "True")]
    public async Task SiteHygieneReadsOnlyFromASessionOnTheExpectedHost(string root, string expected, string same)
    {
        Assert.NotEmpty(SiteHygieneChecks());
        Assert.Equal(ComparingScripts(".SiteHygiene.Scripts."), SiteHygieneChecks().Select(s => s.Name).Order(StringComparer.Ordinal));
        foreach (var script in SiteHygieneChecks())
        {
            var start = script.Text.IndexOf("function Resolve-ProviderHostName {", StringComparison.Ordinal);
            var check = script.Text.IndexOf("function Test-SessionConnection {", StringComparison.Ordinal);
            var end = script.Text.IndexOf("\n}\n", check, StringComparison.Ordinal) + 3;

            var output = await Run($"function Get-Location {{ [pscustomobject]@{{ Drive = [pscustomobject]@{{ Name = 'MCM'; Root = '{root}' }} }} }}\n"
                + $"$ExpectSite = 'MCM'; $ExpectProvider = '{expected}'\n"
                + WithStandInResolver(script.Text[start..end]) + ResolverStandIn + "\nTest-SessionConnection");

            Assert.Equal(same, output.Trim());
        }
    }

    /// <summary>
    /// Stand-ins for the drive and location cmdlets, with a console drive MCM. <paramref name="connected"/> is the site
    /// that the connection of every drive names; null for a connection that names none.
    /// </summary>
    private static string DriveStandIns(string driveRoot, string failingRoot, string? connected)
    {
        var connection = connected is null ? "$null" : $"[pscustomobject]@{{ NamedValueDictionary = @{{ ConnectedSiteCode = '{connected}' }} }}";
        return $$"""
            $global:Connection = {{connection}}
            $global:Drives = @{ MCM = [pscustomobject]@{ Name = 'MCM'; Root = '{{driveRoot}}'; Description = 'console'; Credential = $null; Connection = $global:Connection } }
            $global:Here = [pscustomobject]@{ Path = 'MCM:\'; Drive = [pscustomobject]@{ Name = 'MCM' } }
            function Get-PSDrive { [CmdletBinding()] param($Name, $PSProvider) $global:Drives[$Name] }
            function Remove-PSDrive {
                [CmdletBinding()] param($Name, $PSProvider, [switch]$Force)
                if ($PSProvider -ne 'CMSite') { throw "a removal that is not limited to CMSite: $Name" }
                Write-Host "REMOVED $($global:Drives[$Name].Root)"; $global:Drives.Remove($Name)
            }
            function New-PSDrive {
                [CmdletBinding()] param($Name, $PSProvider, $Root, $Description, $Scope, $Credential)
                if ($global:Drives.ContainsKey($global:Here.Drive.Name)) { throw 'The drive root is not valid.' }
                if ($Root -eq '{{failingRoot}}') { throw "no connection to $Root" }
                $global:Drives[$Name] = [pscustomobject]@{ Name = $Name; Root = $Root; Description = $Description; Credential = $Credential; Connection = $global:Connection }
                Write-Host ("CREATED $Root $Description $Scope".Trim())
            }
            function Set-Location {
                [CmdletBinding()] param([Parameter(Position = 0)]$Path, $LiteralPath)
                Write-Host "LOCATION $Path$LiteralPath"
                $global:Here = [pscustomobject]@{ Path = "$Path$LiteralPath"; Drive = [pscustomobject]@{ Name = "$Path$LiteralPath".Split(':')[0] } }
            }
            function Get-Location { $global:Here }
            """;
    }

    private static string BuilderRun(string driveRoot, string server, string failingRoot, string? connected = null)
    {
        var standIns = DriveStandIns(driveRoot, failingRoot, connected) + "\n$OriginalLocation = Get-Location";
        return standIns + "\n" + WithStandInResolver(BuilderDriveFunctions(Builders()[0].Text)) + "\n" + ResolverStandIn + "\n" + $$"""
            $script:ReplacedSiteDrive = $null
            try {
                Enter-BuilderSiteDrive -Code MCM -Server '{{server}}'
                Assert-BuilderSiteCode -Code MCM
                Write-Host 'BODY'
            }
            catch { Write-Host "FAILED $($_.Exception.Message)" }
            finally { Exit-BuilderSiteDrive -Code MCM -Location $OriginalLocation }
            """;
    }

    /// <summary>
    /// With the real drive cmdlets, on folders instead of sites: the drive that the function opens is still there for the
    /// builder after the function returned, and the console drive is back after the builder.
    /// </summary>
    [Fact]
    public async Task TheDriveThatABuilderOpensLivesOnInTheBuilderAndTheConsoleDriveComesBack()
    {
        var folder = Directory.CreateTempSubdirectory("apkg-sitedrive-").FullName;
        try
        {
            var console = Directory.CreateDirectory(Path.Combine(folder, "console")).FullName;
            var configured = Directory.CreateDirectory(Path.Combine(folder, "configured")).FullName;
            var functions = WithStandInResolver(BuilderDriveFunctions(Builders()[0].Text));
            Assert.Contains("-PSProvider CMSite", functions);
            Assert.Contains("PSProvider = 'CMSite'", functions);
            var builder = Path.Combine(folder, "builder.ps1");
            File.WriteAllText(builder, ResolverStandIn + "\n" + functions.Replace("-PSProvider CMSite", "-PSProvider FileSystem").Replace("PSProvider = 'CMSite'", "PSProvider = 'FileSystem'") + "\n" + $$"""
                $OriginalLocation = Get-Location
                $script:ReplacedSiteDrive = $null
                Enter-BuilderSiteDrive -Code QZ7 -Server '{{configured}}'
                try { "in the builder: $((Get-PSDrive -Name QZ7).Root) at $((Get-Location).Path)" }
                finally { Exit-BuilderSiteDrive -Code QZ7 -Location $OriginalLocation }
                """, new System.Text.UTF8Encoding(true));

            var output = await Run($$"""
                $ErrorActionPreference = 'Stop'
                New-PSDrive -Name QZ7 -PSProvider FileSystem -Root '{{console}}' -Scope Global | Out-Null
                Set-Location QZ7:
                & '{{builder}}'
                "after: $((Get-PSDrive -Name QZ7).Root) at $((Get-Location).Path)"
                """);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal([$"in the builder: {configured} at QZ7:\\", $"after: {console} at QZ7:\\"], lines);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Every shipped builder, as a whole, with stand-ins for the drive cmdlets and for the first cmdlets that write:
    /// a drive whose connection names another site stops the builder before it writes.
    /// </summary>
    [Theory]
    [InlineData("ABC", false)]
    [InlineData("mcm", true)]
    [InlineData(null, true)]
    public async Task ABuilderWritesOnlyThroughADriveThatServesItsSite(string? connected, bool writes)
    {
        var folder = Directory.CreateTempSubdirectory("apkg-sitecode-").FullName;
        try
        {
            var files = Builders().Select((b, i) =>
            {
                var path = Path.Combine(folder, $"builder{i}.ps1");
                File.WriteAllText(path, b.Text, new System.Text.UTF8Encoding(true));
                return $"'{path}'";
            }).ToList();

            var output = await Run(DriveStandIns("CM01", "none", connected) + "\n" + $$"""
                $env:SMS_ADMIN_UI_PATH = '{{folder}}\bin\i386'
                function Get-Module { [CmdletBinding()] param($Name) 'loaded' }
                function Get-CMApplication { }
                function New-CMConfigurationItem { throw 'WRITE' }
                function New-CMBaseline { throw 'WRITE' }
                foreach ($builder in {{string.Join(",", files)}}) {
                    try { & $builder -SiteCode MCM -SiteServer CM01 *>$null; "RAN" }
                    catch { "$($_.Exception.Message)" }
                }
                """);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.NotEmpty(files);
            Assert.Equal(files.Count, lines.Length);
            var expected = writes ? "WRITE" : "The SMS Provider of the drive MCM: serves site ABC, not site MCM. Nothing was changed.";
            Assert.All(lines, l => Assert.Equal(expected, l));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// A new CMSite drive fails while the location is on a CMSite drive. Every builder runs here from the console drive
    /// MCM and needs a drive that does not exist yet; it must open it, write, and return to the console drive.
    /// </summary>
    [Fact]
    public async Task EveryBuilderOpensAMissingSiteDriveFromTheLocationOnAnotherSiteDrive()
    {
        var folder = Directory.CreateTempSubdirectory("apkg-seconddrive-").FullName;
        try
        {
            var files = Builders().Select((b, i) =>
            {
                var path = Path.Combine(folder, $"builder{i}.ps1");
                File.WriteAllText(path, b.Text, new System.Text.UTF8Encoding(true));
                return $"'{path}'";
            }).ToList();

            var output = await Run(DriveStandIns("CM01", "none", null) + "\n" + $$"""
                $env:SMS_ADMIN_UI_PATH = '{{folder}}\bin\i386'
                function Get-Module { [CmdletBinding()] param($Name) 'loaded' }
                function Get-CMApplication { }
                function New-CMConfigurationItem { throw "WRITE from $($global:Here.Drive.Name)" }
                function New-CMBaseline { throw "WRITE from $($global:Here.Drive.Name)" }
                $console = $global:Here
                foreach ($builder in {{string.Join(",", files)}}) {
                    $global:Here = $console
                    $global:Drives.Remove('QZ1')
                    try { & $builder -SiteCode QZ1 -SiteServer CM02 6>$null; "RAN" }
                    catch { "$($_.Exception.Message), then at $($global:Here.Path)" }
                }
                """);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(l => !l.StartsWith("LOCATION", StringComparison.Ordinal) && !l.StartsWith("CREATED", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(files);
            Assert.Equal(files.Count, lines.Count);
            Assert.All(lines, l => Assert.Equal(@"WRITE from QZ1, then at MCM:\", l));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A site code with a wildcard would name several drives. The parameter check refuses it before the script runs.</summary>
    [Theory]
    [InlineData("M*")]
    [InlineData("MC?")]
    [InlineData("[M]")]
    [InlineData("MCMX")]
    public async Task ABuilderRefusesASiteCodeThatIsNotThreeLettersOrDigits(string code)
    {
        var folder = Directory.CreateTempSubdirectory("apkg-sitecode-").FullName;
        try
        {
            var files = Builders().Select((b, i) =>
            {
                var path = Path.Combine(folder, $"builder{i}.ps1");
                File.WriteAllText(path, b.Text, new System.Text.UTF8Encoding(true));
                return $"'{path}'";
            }).ToList();

            var output = await Run($$"""
                foreach ($builder in {{string.Join(",", files)}}) {
                    try { & $builder -SiteCode '{{code}}' -SiteServer CM01; "RAN" }
                    catch { "$($_.FullyQualifiedErrorId)" }
                }
                """);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.NotEmpty(files);
            Assert.Equal(files.Count, lines.Length);
            Assert.All(lines, l => Assert.StartsWith("ParameterArgumentValidationError", l));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ABuilderChecksTheServedSiteFirstInItsMainBlockAndRemovesOnlySiteDrives()
    {
        Assert.All(Builders(), b =>
        {
            var main = b.Text.IndexOf("\ncatch { Exit-BuilderSiteDrive -Code $SiteCode -Location $OriginalLocation; throw }\n", StringComparison.Ordinal);
            var first = b.Text.IndexOf("\ntry {\n", main, StringComparison.Ordinal);
            Assert.True(main > 0 && first > main, b.Name);
            Assert.StartsWith("\ntry {\n    Assert-BuilderSiteCode -Code $SiteCode\n", b.Text[first..]);
            var removals = b.Text.Split('\n').Where(l => l.Contains("Remove-PSDrive", StringComparison.Ordinal)).ToList();
            Assert.Equal(2, removals.Count);
            Assert.All(removals, l => Assert.Contains("Remove-PSDrive -Name $Code -PSProvider CMSite -Force", l));
        });
    }

    private static string[] Steps(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Replace(Environment.GetEnvironmentVariable("SystemRoot")!, "%SystemRoot%", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    [Fact]
    public async Task ABuilderReplacesADriveOfAnotherDomainAndPutsItBack()
    {
        var steps = Steps(await Run(BuilderRun("CM01.fabrikam.com", "CM01", "none")));

        Assert.Equal(
            [
                "LOCATION %SystemRoot%", "REMOVED CM01.fabrikam.com", "LOCATION %SystemRoot%", "CREATED CM01  Script", "LOCATION MCM:", "BODY",
                "LOCATION %SystemRoot%", "REMOVED CM01", "CREATED CM01.fabrikam.com console Global", @"LOCATION MCM:\"
            ],
            steps);
    }

    [Fact]
    public async Task ABuilderKeepsTheDriveOfAHostThatDnsConfirms()
    {
        var steps = Steps(await Run(BuilderRun("CM01.contoso.com", "CM01", "none")));

        Assert.Equal(["LOCATION MCM:", "BODY", @"LOCATION MCM:\"], steps);
    }

    [Fact]
    public async Task ABuilderPutsTheDriveBackWhenTheNewDriveDoesNotOpen()
    {
        var steps = Steps(await Run(BuilderRun("CM01.fabrikam.com", "CM02.contoso.com", "CM02.contoso.com")));

        Assert.Equal(
            [
                "LOCATION %SystemRoot%", "REMOVED CM01.fabrikam.com", "LOCATION %SystemRoot%", "FAILED no connection to CM02.contoso.com",
                "LOCATION %SystemRoot%", "CREATED CM01.fabrikam.com console Global", @"LOCATION MCM:\"
            ],
            steps);
    }

    [Fact]
    public async Task ABuilderSaysWhenTheReplacedDriveDoesNotComeBackAndDoesNotReturnToIt()
    {
        var output = await Run(BuilderRun("CM01.fabrikam.com", "CM02.contoso.com", "CM01.fabrikam.com"));

        Assert.Contains("The drive MCM: named CM01.fabrikam.com before this script. It was not restored.", output.ReplaceLineEndings(""));
        Assert.DoesNotContain(@"LOCATION MCM:\", output);
    }
}
