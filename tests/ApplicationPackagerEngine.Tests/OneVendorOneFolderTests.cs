using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Supersedence;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The publisher a definition declares wins over the installer, the definitions of one vendor share one folder on the content
/// share, and an application published under an earlier publisher is still superseded.
/// </summary>
public sealed class OneVendorOneFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-vendor-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("tableaudesktop.json")]
    [InlineData("tableauprep.json")]
    [InlineData("tableaureader.json")]
    public void EveryTableauProductStagesUnderSalesforce(string file)
    {
        var def = DefinitionFixture.Load(file);
        var metadata = new InstallerMetadata { ProductName = def.CMName, Manufacturer = "Tableau Software, LLC", ProductVersion = "26.3.1" };

        Assert.Equal("Salesforce", def.Vendor);
        Assert.Null(def.VendorFolder);
        foreach (var read in new[] { metadata, null })
            Assert.Equal("Salesforce", StagingService.ResolveStageIdentity(def, "2026.3.2", "Tableau Software, LLC", read).Publisher);
        Assert.Contains("Salesforce (Tableau)", def.EarlierPublishers!);
    }

    [Fact]
    public void ADeclaredPublisherWinsWithoutAFixedName()
    {
        var def = new AppDefinition { Application = "Widget (x64)", Vendor = "Contoso", Publisher = "Contoso Ltd" };

        Assert.Equal("Contoso Ltd", StagingService.ResolveStageIdentity(def, "1.0", "Someone Else", null).Publisher);
    }

    [Fact]
    public async Task ADeclaredPublisherAndVendorFolderReachTheManifestOfAnMsiStage()
    {
        var msi = Path.Combine(AppContext.BaseDirectory, "Fixtures", "WsusRules", "seven-zip.msi");
        var version = new MsiInspectionService().ReadProperties(msi).ProductVersion!;
        var def = new AppDefinition
        {
            Id = "vendorfolder", Application = "Widget (x64)", CMName = "Widget", Vendor = "Contoso", Publisher = "Contoso Ltd",
            VendorFolder = "Contoso", InstallerType = "MSI", DownloadUrl = "https://example.invalid/widget.msi",
            Detection = new DetectionConfig
            {
                Type = "RegistryKeyValue", RegistryKeyTemplate = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{ProductCode}",
                ValueName = "DisplayVersion", PropertyType = "Version", Operator = "GreaterEquals"
            }
        };
        var content = Path.Combine(_root, StageFolder.Name(def), version);
        Directory.CreateDirectory(content);
        File.Copy(msi, Path.Combine(content, "widget.msi"));
        var service = new StagingService(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(),
            new WrapperGeneratorService(), new ManifestService());

        var result = await service.StageAsync(def, _root, knownVersion: version);

        Assert.True(result.Success, result.ErrorMessage);
        var manifest = new ManifestService().Read(result.ManifestPath!);
        Assert.Equal("Contoso Ltd", manifest.Publisher);
        Assert.Equal("Contoso", manifest.VendorFolder);
        var share = Path.Combine(_root, "share");
        var staged = await new BareStaging().StageToNetworkAsync(manifest, content, share);
        Assert.StartsWith(Path.Combine(share, "Applications", "Contoso") + Path.DirectorySeparatorChar, staged.NetworkContentPath);
    }

    [Theory]
    [InlineData("Microsoft", "Dotnet10x64 Dotnet11x64 Dotnet9x64 Dotnet9x86 dotnet8-x64 dotnet8-x86 aspnethostingbundle8 aspnethostingbundle10 azurepowershell msodbcsql18 msoledb msvcruntimesx64 msvcruntimesx86 powershell7 powershell7msix vs2026 edge m365apps-x64")]
    [InlineData("Google", "chrome-x64 chromeremotedesktophost gcpw go googledrive iapdesktop androidstudio")]
    [InlineData("Amazon Web Services", "amazondcv amazonworkspaces awssamcli awsssmplugin redshiftodbc")]
    [InlineData("Cisco", "webex duodesktop")]
    [InlineData("Dell", "dellcommandupdate rvtools")]
    [InlineData("Citrix", "citrixworkspacecr citrixworkspace-ltsr-x64 citrixworkspace-ltsr-x86 citrixworkspace-ltsr-arm64")]
    [InlineData("KDE", "kdiff3 krita")]
    [InlineData("Salesforce", "tableaudesktop tableauprep tableaureader salesforcecli")]
    public void TheDefinitionsOfOneVendorShareOneFolder(string folder, string ids)
    {
        foreach (var id in ids.Split(' '))
        {
            var def = DefinitionFixture.Load(id + ".json");
            var fixedPublisher = !string.IsNullOrWhiteSpace(def.AppName) || def.InstallerType == "ODT";
            var named = def.VendorFolder ?? def.Publisher ?? (fixedPublisher ? def.Vendor : "(publisher of the installer)");

            Assert.True(folder == named, $"{id} stages under '{named}', not '{folder}'.");
        }
    }

    [Fact]
    public void SupersedenceFindsApplicationsOfEveryEarlierPublisher()
    {
        var manifest = new StageManifest
        {
            AppName = "Tableau Prep Builder", SoftwareVersion = "2026.3.2", Publisher = "Salesforce",
            EarlierPublishers = DefinitionFixture.Load("tableauprep.json").EarlierPublishers
        };
        var key = SupersedenceKey.For(manifest)!;

        // "Salesforce, Inc" is the publisher the Tableau installer names.
        foreach (var publisher in manifest.EarlierPublishers!.Append("Salesforce").Append("Salesforce, Inc"))
        {
            var result = SupersedenceLookup.Choose(
                [new LineApplication("old", "Tableau Prep Builder - 2026.1.0", "2026.1.0", false, [], publisher)],
                "Tableau Prep Builder - 2026.3.2", "2026.3.2", key);
            Assert.Equal("old", result.Old?.CiId);
        }
        Assert.False(key.MatchesPublisher("Contoso"));
    }
}
