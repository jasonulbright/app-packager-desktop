using System.Text.Json;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The installer type and framework of a definition fit the file that its stage downloads. WinMerge named the MSI framework for an EXE
/// and its stage ended with an error; new Teams named the EXE type for an MSIX and its stage refused the download.
/// </summary>
public sealed class InstallerFrameworkAndFileTypeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "apd-filetype-" + Guid.NewGuid().ToString("N"));

    public InstallerFrameworkAndFileTypeTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => TestCleanup.DeleteDirectory(_folder);

    private static string DefinitionsRoot => Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerEngine", "Definitions");

    private static AppDefinition Shipped(string file) => JsonSerializer.Deserialize<AppDefinition>(
        File.ReadAllText(Path.Combine(DefinitionsRoot, file)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    /// <summary>The kind of file a definition names in its file name or download address; empty when it names none.</summary>
    private static string NamedFileType(AppDefinition def)
    {
        foreach (var text in new[] { def.InstallerFileName, def.DownloadUrl, def.VersionScraper.DownloadUrlQuery,
                     string.Join(" ", def.VersionScraper.Hops?.Select(h => h.Pattern) ?? []) })
        {
            var matches = Regex.Matches((text ?? "").Replace("\\", ""), @"\.(exe|msi|msixbundle|msix|appxbundle|appx|zip|msp)(?![a-z0-9])", RegexOptions.IgnoreCase);
            if (matches.Count == 0) continue;
            var found = matches[^1].Groups[1].Value.ToLowerInvariant();
            return found is "msixbundle" or "appxbundle" or "appx" ? "msix" : found;
        }
        return "";
    }

    [Fact]
    public void EveryShippedDefinitionNamesATypeAndAFrameworkThatItsFileCanHave()
    {
        var wrong = new List<string>();
        var read = 0;
        foreach (var path in Directory.GetFiles(DefinitionsRoot, "*.json"))
        {
            var def = Shipped(Path.GetFileName(path));
            var name = Path.GetFileName(path);
            read++;
            var type = def.InstallerType.ToUpperInvariant();
            var framework = def.InstallerFramework ?? "";
            var file = NamedFileType(def);
            if (type == "MSI" && framework is not ("" or "NativeMSI")) wrong.Add($"{name}: type MSI, framework {framework}");
            if (framework == "NativeMSI" && type != "MSI") wrong.Add($"{name}: framework NativeMSI, type {type}");
            if (framework == "MSIX" && type != "MSIX") wrong.Add($"{name}: framework MSIX, type {type}");
            if (file == "msix" && type != "MSIX") wrong.Add($"{name}: an MSIX file, type {type}");
            if (file == "msi" && type != "MSI") wrong.Add($"{name}: an MSI file, type {type}");
            if (file == "exe" && type is "MSI" or "MSIX" && def.ExtractSetup is null) wrong.Add($"{name}: an EXE file, type {type}");
        }

        // The loop read the catalog and not an empty or a wrong folder: it read a file, and every file that it read is a definition that the build ships.
        // The check goes from the source to the build output only, so a file that an older build left in the output folder fails nothing.
        Assert.True(read > 0, "No definition was read.");
        var shipped = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Definitions"), "*.json").Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notShipped = Directory.GetFiles(DefinitionsRoot, "*.json").Select(Path.GetFileName).Where(name => !shipped.Contains(name)).ToList();
        Assert.True(notShipped.Count == 0, "Read but not in the build output: " + string.Join(", ", notShipped));
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Theory]
    [InlineData("tool-setup.exe", "NativeMSI")]
    [InlineData("tool-setup.exe", "MSIX")]
    public async Task AFrameworkThatTheFileCannotHaveIsNotTaken(string file, string hint)
    {
        var path = Path.Combine(_folder, file);
        File.Copy(typeof(StagingService).Assembly.Location, path);
        var service = new InstallerIdentificationService(new ArchiveExtractionService(), new MsiInspectionService());

        Assert.NotEqual(hint, await service.IdentifyAsync(path, hint));
    }

    [Theory]
    [InlineData("a.msi", "NativeMSI")]
    [InlineData("a.exe", "InnoSetup")]
    [InlineData("a.msix", "MSIX")]
    [InlineData("a.msi", "NSIS")]
    public async Task AFrameworkThatTheFileCanHaveIsTaken(string file, string hint)
    {
        var service = new InstallerIdentificationService(new ArchiveExtractionService(), new MsiInspectionService());

        Assert.Equal(hint, await service.IdentifyAsync(Path.Combine(_folder, file), hint));
    }

    [Fact]
    public void NewTeamsStagesTheMsixAndMicrosoftsBootstrapper()
    {
        var def = Shipped("teams.json");

        ExtraFileService.Validate(def);
        var setup = ExtraFileService.Describe(def).Bootstrapper!;

        Assert.Equal("MSIX", def.InstallerType);
        Assert.Equal("teamsbootstrapper.exe", setup.FileName);
        Assert.Equal(["-p", "-o", "{PackagePath}"], setup.InstallArguments);
        Assert.Equal(["-x"], setup.UninstallArguments);
        Assert.Equal("Microsoft Corporation", Assert.Single(def.ExtraFiles!).RequiredSigner);
    }

    [Theory]
    [InlineData("signer")]
    [InlineData("install")]
    [InlineData("uninstall")]
    [InlineData("name")]
    [InlineData("second file")]
    [InlineData("exe type")]
    [InlineData("kind with a space")]
    [InlineData("imported")]
    [InlineData("signer with a quote")]
    [InlineData("signer that is not ascii")]
    public void ABootstrapperThatCannotRunSafelyIsRefused(string fault)
    {
        var def = Shipped("teams.json");
        var file = def.ExtraFiles![0];
        if (fault == "signer") file.RequiredSigner = "";
        if (fault == "install") file.InstallArguments = ["-p"];
        if (fault == "uninstall") file.UninstallArguments = [];
        if (fault == "name") file.FileName = "setup.cmd";
        if (fault == "second file") def.ExtraFiles = [file, new ExtraFileConfig { Kind = "License", FileName = "l.xml", DownloadUrl = "https://x/l.xml" }];
        if (fault == "exe type") def.InstallerType = "EXE";
        if (fault == "signer with a quote") file.RequiredSigner = "Foo \"Bar\" Ltd";
        if (fault == "signer that is not ascii") file.RequiredSigner = "M\u00fcller GmbH";
        if (fault == "kind with a space") file.Kind = "Bootstrapper ";
        if (fault == "imported") def.SourceOrigin = ApplicationPackagerEngine.Models.Workbench.ApplicationOrigin.Imported;

        Assert.Throws<InvalidOperationException>(() => ExtraFileService.Validate(def));
    }

    [Fact]
    public void AFileThatIsNotSignedByTheNamedOrganizationIsRefused()
    {
        var unsigned = Path.Combine(_folder, "unsigned.exe");
        File.WriteAllText(unsigned, "not a signed program");

        Assert.Throws<InvalidOperationException>(() => AuthenticodeVerifier.RequireSigner(unsigned, "Microsoft Corporation"));
        // The .NET host of this run carries Microsoft's own signature.
        AuthenticodeVerifier.RequireSigner(Environment.ProcessPath!, "Microsoft Corporation");
        Assert.Throws<InvalidOperationException>(() => AuthenticodeVerifier.RequireSigner(Environment.ProcessPath!, "Microsoft"));
    }

    [Theory]
    [InlineData("ExtraFiles")]
    [InlineData("FallbackDownloadUrl")]
    [InlineData("InstallerTypeOverrides")]
    public void AFeedCannotUnblockCodeThatTheUnblockWindowDoesNotShow(string property)
    {
        // A script alone can be unblocked; each of these beside it keeps the definition blocked.
        var def = new AppDefinition { Id = "x", Application = "X", InstallerType = "MSIX", Detection = new DetectionConfig { Type = "Script" } };
        Assert.True(Services.VendorImport.DefinitionUnblock.CanUnblock(def));
        if (property == "ExtraFiles") def.ExtraFiles = Shipped("teams.json").ExtraFiles;
        if (property == "FallbackDownloadUrl") def.FallbackDownloadUrl = "https://elsewhere.contoso.com/x.exe";
        if (property == "InstallerTypeOverrides") def.InstallerTypeOverrides = Shipped("notepadplusplus.json").InstallerTypeOverrides;

        Assert.False(Services.VendorImport.DefinitionUnblock.CanUnblock(def));
        Assert.Equal(Services.VendorImport.DefinitionCode.Find(def), Services.VendorImport.DefinitionUnblock.Analyze(def).Select(i => i.Name));
    }

    [Theory]
    [InlineData("ExtraFiles")]
    [InlineData("FallbackDownloadUrl")]
    [InlineData("InstallerTypeOverrides")]
    public void AStoredImportedDefinitionWithSuchCodeDoesNotStageAndOffersNoTypeSwitch(string property)
    {
        var def = Shipped("notepadplusplus.json");
        if (property != "InstallerTypeOverrides") def.InstallerTypeOverrides = null;
        if (property == "ExtraFiles") def.ExtraFiles = Shipped("teams.json").ExtraFiles;
        if (property == "FallbackDownloadUrl") def.FallbackDownloadUrl = "https://elsewhere.contoso.com/x.exe";
        Assert.Null(Services.VendorImport.DefinitionUnblock.StoredRefusal(def));

        def.SourceOrigin = ApplicationPackagerEngine.Models.Workbench.ApplicationOrigin.Imported;

        Assert.Contains(property, Services.VendorImport.DefinitionUnblock.StoredRefusal(def));
        Assert.Empty(InstallerTypeSwitch.Choices(def));
        Assert.Same(def, InstallerTypeSwitch.Apply(def, "MSI"));
    }

    [Theory]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation, C=US", "Microsoft Corporation", true)]
    [InlineData("CN=x, O=\"Example, Inc.\", C=US", "Example, Inc.", true)]
    [InlineData("CN=x, O=Microsoft Corporation Evil, C=US", "Microsoft Corporation", false)]
    [InlineData("CN=\"x, O=Microsoft Corporation\", O=Other, C=US", "Microsoft Corporation", false)]
    public void TheOrganizationOfASignerIsReadFromItsName(string subject, string organization, bool named) =>
        Assert.Equal(named, AuthenticodeVerifier.NamesOrganization(
            new System.Security.Cryptography.X509Certificates.X500DistinguishedName(subject), organization));

    [Fact]
    public void AnArgumentWithASpaceStaysOneArgumentAndTheDeviceChecksTheOrganization()
    {
        var extras = new MsixExtras([], null, new MsixBootstrapper("setup.exe", "Contoso, Inc.",
            ["-o", "{PackagePath}", "--log=C:\\Program Files\\x.log", "--dir=C:\\Program Files\\App\\"], ["-x"]));

        new WrapperGeneratorService().GenerateMsixWrappers(_folder, "a.msix", null, true, null, null, extras);
        var install = File.ReadAllText(Path.Combine(_folder, "install.ps1"));

        Assert.Contains("'\"--log=C:\\Program Files\\x.log\"'", install);
        Assert.Contains("'\"--dir=C:\\Program Files\\App\\\\\"'", install);
        Assert.Contains("$signer = 'Contoso, Inc.'", install);
        Assert.Contains("SubjectName.Format($true)", install);
        // Letter case does not count, as in the check at stage.
        Assert.DoesNotContain("-ceq", install);
        Assert.Contains("Bootstrapper signed by another organization", install);
    }

    [Fact]
    public void TheWrappersRunTheBootstrapperWithTheFullPathOfThePackage()
    {
        var extras = ExtraFileService.Describe(Shipped("teams.json"));

        new WrapperGeneratorService().GenerateMsixWrappers(_folder, "MSTeams-x64-1.0.msix", "ABC", true, "8wekyb3d8bbwe", null, extras);
        var install = File.ReadAllText(Path.Combine(_folder, "install.ps1"));
        var uninstall = File.ReadAllText(Path.Combine(_folder, "uninstall.ps1"));

        Assert.Contains("$msixPath = Join-Path $PSScriptRoot 'MSTeams-x64-1.0.msix'", install);
        Assert.Contains("-ArgumentList @('-p', '-o', ('\"' + '' + $msixPath + '' + '\"'))", install);
        Assert.Contains("Exit-Wrapper $proc.ExitCode", install);
        Assert.Contains("$setupSignature.Status -ne 'Valid'", install);
        Assert.DoesNotContain("Add-AppxProvisionedPackage", install);
        Assert.Contains("-ArgumentList @('-x')", uninstall);
        Assert.Contains("Exit-Wrapper $proc.ExitCode", uninstall);
    }
}
