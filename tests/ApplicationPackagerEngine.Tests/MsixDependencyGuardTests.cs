using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.AddFromInstaller;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A stage compares the PackageDependency entries of an MSIX manifest with the framework packages under Dependencies in
/// the content folder. A framework package that is staged too old, or that is neither staged nor part of Windows, stops
/// the stage. The AxCrypt definition ships such a package from a nested folder of the Windows App Runtime archive.
/// </summary>
public sealed class MsixDependencyGuardTests : IDisposable
{
    private const string Microsoft = "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US";
    private const string Runtime = "Microsoft.WindowsAppRuntime.1.7";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "msix-dependency-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _content;
    private readonly List<string> _log = [];

    public MsixDependencyGuardTests()
    {
        _content = Path.Combine(_dir, "content");
        Directory.CreateDirectory(_content);
    }

    public void Dispose() => TestCleanup.DeleteDirectory(_dir);

    private static string Needs(string name, string minimum, string extra = "") =>
        $"<PackageDependency Name=\"{name}\" MinVersion=\"{minimum}\" Publisher=\"{Microsoft}\" {extra}/>";

    private static string Manifest(string name, string version, string architecture, string dependencies, string publisher = "CN=Contoso") =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
        + "<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\" xmlns:uap6=\"http://schemas.microsoft.com/appx/manifest/uap/windows10/6\">"
        + $"<Identity Name=\"{name}\" Version=\"{version}\" Publisher=\"{publisher}\" ProcessorArchitecture=\"{architecture}\"/>"
        + $"<Dependencies><TargetDeviceFamily Name=\"Windows.Desktop\" MinVersion=\"10.0.17763.0\" MaxVersionTested=\"10.0.22621.0\"/>{dependencies}</Dependencies></Package>";

    private string Package(string path, string manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return MsixFixture.WritePackage(Path.GetDirectoryName(path)!, Path.GetFileName(path), manifest);
    }

    private string App(params string[] dependencies) =>
        Package(Path.Combine(_content, "app.msix"), Manifest("Contoso.App", "1.0.0.0", "x64", string.Concat(dependencies)));

    private void Staged(string architecture, string name, string version, string publisher = Microsoft) =>
        Package(Path.Combine(_content, "Dependencies", architecture, $"{name}_{version}.msix"), Manifest(name, version, architecture, "", publisher));

    private void Check(string package, string? architecture = "x64") => MsixDependencyGuard.Check(package, _content, architecture, _log.Add);

    [Fact]
    public void ADependencyThatIsNotStagedStopsTheStage()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Check(App(Needs(Runtime, "7000.522.1444.0"))));

        Assert.Contains($"{Runtime} 7000.522.1444.0 (x64): not in the content folder", ex.Message);
    }

    [Fact]
    public void ADependencyThatIsStagedTooOldStopsTheStage()
    {
        var app = App(Needs(Runtime, "7000.522.1444.0"));
        Staged("x64", Runtime, "7000.456.1632.0");

        var ex = Assert.Throws<InvalidOperationException>(() => Check(app));

        Assert.Contains("only version 7000.456.1632.0", ex.Message);
    }

    [Theory]
    [InlineData("7000.522.1444.0")]
    [InlineData("7000.785.2325.0")]
    public void ADependencyThatIsStagedAtTheMinimumOrNewerPasses(string version)
    {
        var app = App(Needs(Runtime, "7000.522.1444.0"));
        Staged("x64", Runtime, version);

        Check(app);

        Assert.Contains(_log, l => l.Contains("MSIX dependency staged") && l.Contains(version));
    }

    [Fact]
    public void APackageOfAnotherArchitectureOrPublisherDoesNotSatisfyTheDependency()
    {
        var app = App(Needs(Runtime, "7000.522.1444.0"));
        Staged("arm64", Runtime, "7000.785.2325.0");
        Staged("x64", Runtime, "7000.785.2325.0", "CN=Someone Else");

        Assert.Throws<InvalidOperationException>(() => Check(app));
    }

    [Theory]
    [InlineData("Microsoft.VCLibs.140.00")]
    [InlineData("Microsoft.VCLibs.140.00.UWPDesktop")]
    [InlineData("Microsoft.UI.Xaml.2.8")]
    [InlineData("Microsoft.NET.Native.Runtime.2.2")]
    [InlineData("Microsoft.UI.Xaml.CBS")]
    [InlineData("Microsoft.WindowsAppRuntime.CBS.1.6")]
    public void AFrameworkPackageOfWindowsNeedsNoStagedCopy(string name)
    {
        Check(App(Needs(name, "1.0.0.0")));

        Assert.Contains(_log, l => l.Contains("MSIX dependency of Windows") && l.Contains(name));
    }

    [Theory]
    [InlineData("Microsoft.WindowsAppRuntime.1.8")]
    [InlineData("Microsoft.VCLibs.120.00")]
    [InlineData("Microsoft.DirectXRuntime")]
    public void AnotherFrameworkPackageIsNotPartOfWindows(string name) => Assert.False(MsixDependencyGuard.ShipsWithWindows(name));

    [Fact]
    public void AStagedFrameworkPackageOfWindowsThatIsTooOldStillStopsTheStage()
    {
        var app = App(Needs("Microsoft.VCLibs.140.00", "14.0.33519.0"));
        Staged("x64", "Microsoft.VCLibs.140.00", "14.0.30704.0");

        Assert.Throws<InvalidOperationException>(() => Check(app));
    }

    [Fact]
    public void AnOptionalDependencyAndAPackageWithoutDependenciesPass()
    {
        Check(App(Needs(Runtime, "7000.522.1444.0", "uap6:Optional=\"true\"")));
        File.Delete(Path.Combine(_content, "app.msix"));
        Check(App());

        Assert.Empty(_log);
    }

    private string Bundle(params (string Architecture, string Dependencies)[] packages)
    {
        var path = Path.Combine(_content, "app.msixbundle");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var list = string.Concat(packages.Select(p =>
            $"<Package Type=\"application\" Version=\"1.0.0.0\" Architecture=\"{p.Architecture}\" FileName=\"app_{p.Architecture}.msix\" Offset=\"0\" Size=\"1\"/>"));
        using (var writer = new StreamWriter(zip.CreateEntry("AppxMetadata/AppxBundleManifest.xml").Open(), Encoding.UTF8))
            writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?><Bundle xmlns=\"http://schemas.microsoft.com/appx/2013/bundle\" SchemaVersion=\"5.0\">"
                + $"<Identity Name=\"Contoso.App\" Publisher=\"CN=Contoso\" Version=\"1.0.0.0\"/><Packages>{list}</Packages></Bundle>");
        foreach (var (architecture, dependencies) in packages)
        {
            var inner = Package(Path.Combine(_dir, "inner", $"app_{architecture}.msix"), Manifest("Contoso.App", "1.0.0.0", architecture, dependencies));
            zip.CreateEntryFromFile(inner, $"app_{architecture}.msix");
        }
        return path;
    }

    [Fact]
    public void ABundleIsCheckedForTheDefinitionArchitectureAndEachArchitectureWithADependencyFolder()
    {
        var needed = Needs(Runtime, "8000.616.304.0");
        var bundle = Bundle(("x64", needed), ("arm64", needed), ("x86", needed));
        Staged("x64", Runtime, "8000.616.304.0");

        Check(bundle);

        Staged("arm64", Runtime, "8000.100.0.0");
        var ex = Assert.Throws<InvalidOperationException>(() => Check(bundle));
        Assert.Contains("(arm64)", ex.Message);
        Assert.DoesNotContain("(x86)", ex.Message);
    }

    [Fact]
    public void ABundledPackageInAFolderOfTheBundleIsChecked()
    {
        var path = Path.Combine(_content, "app.msixbundle");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("AppxMetadata/AppxBundleManifest.xml").Open(), Encoding.UTF8))
                writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?><Bundle xmlns=\"http://schemas.microsoft.com/appx/2013/bundle\" SchemaVersion=\"5.0\">"
                    + "<Identity Name=\"Contoso.App\" Publisher=\"CN=Contoso\" Version=\"1.0.0.0\"/><Packages>"
                    + "<Package Type=\"application\" Version=\"1.0.0.0\" Architecture=\"x64\" FileName=\"AppxMetadata\\Stub\\app_x64_stub.msix\" Offset=\"0\" Size=\"1\"/></Packages></Bundle>");
            var inner = Package(Path.Combine(_dir, "inner", "stub.msix"), Manifest("Contoso.App", "1.0.0.0", "x64", Needs(Runtime, "8000.616.304.0")));
            zip.CreateEntryFromFile(inner, "AppxMetadata/Stub/app_x64_stub.msix");
        }

        Assert.Throws<InvalidOperationException>(() => Check(path));
        Assert.DoesNotContain(_log, l => l.Contains("does not hold"));
    }

    [Fact]
    public void ABundleThatDoesNotHoldAListedPackageSaysSo()
    {
        var path = Path.Combine(_content, "app.msixbundle");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("AppxMetadata/AppxBundleManifest.xml").Open(), Encoding.UTF8);
            writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?><Bundle xmlns=\"http://schemas.microsoft.com/appx/2013/bundle\" SchemaVersion=\"5.0\">"
                + "<Identity Name=\"Contoso.App\" Publisher=\"CN=Contoso\" Version=\"1.0.0.0\"/><Packages>"
                + "<Package Type=\"application\" Version=\"1.0.0.0\" Architecture=\"x64\" FileName=\"gone.msix\" Offset=\"0\" Size=\"1\"/></Packages></Bundle>");
        }

        Check(path);

        Assert.Contains(_log, l => l.Contains("does not hold gone.msix"));
    }

    // ---- the stage -------------------------------------------------------------------------------

    [Theory]
    [InlineData("Microsoft.VCLibs.140.00.UWPDesktop", true)]
    [InlineData("Microsoft.WindowsAppRuntime.1.7", false)]
    public async Task TheStageStopsOnlyForAMissingFrameworkPackageThatWindowsDoesNotShip(string dependency, bool stages)
    {
        using var bed = new AddFromInstallerTestBed();
        var installer = bed.Msix(signature: MsixFixture.SignatureBlob().P7x, dependencyName: dependency);
        var service = bed.Real();
        var review = await service.AnalyzeAsync(installer, new Progress<string>(), CancellationToken.None);
        var saved = await service.SaveAsync(review, new Services.AddFromInstaller.AddSaveOptions(DefinitionsFolder: bed.Definitions), CancellationToken.None);
        var definition = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(saved.FilePath))!;
        var staging = new StagingService(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(), new WrapperGeneratorService(), new ManifestService());

        var result = await staging.StageAsync(definition, Path.Combine(bed.Root, "download"));

        Assert.True(result.Success == stages, result.ErrorMessage);
        if (!stages) Assert.Contains("needs framework packages that the stage does not supply", result.ErrorMessage);
    }

    [Fact]
    public void AFindingThatIsNotRefusedNamesTheFrameworkPackageInAWarning()
    {
        MsixDependencyGuard.Check(App(Needs(Runtime, "7000.522.1444.0")), _content, "x64", _log.Add, refuse: false);

        var warning = Assert.Single(_log, l => l.StartsWith("WARNING:", StringComparison.Ordinal));
        Assert.Contains($"{Runtime} 7000.522.1444.0 (x64): not in the content folder", warning);
        Assert.Contains("The stage goes on.", warning);
    }

    [Fact]
    public async Task ADefinitionOfTheUserStagesWithAWarningForAMissingFrameworkPackage()
    {
        using var bed = new AddFromInstallerTestBed();
        var installer = bed.Msix(signature: MsixFixture.SignatureBlob().P7x, dependencyName: Runtime);
        var service = bed.Real();
        var review = await service.AnalyzeAsync(installer, new Progress<string>(), CancellationToken.None);
        var saved = await service.SaveAsync(review, new Services.AddFromInstaller.AddSaveOptions(DefinitionsFolder: bed.Definitions), CancellationToken.None);
        var definition = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(saved.FilePath))!;
        definition.SourceOrigin = Models.Workbench.ApplicationOrigin.Custom;
        var staging = new StagingService(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(), new WrapperGeneratorService(), new ManifestService());
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();

        var result = await staging.StageAsync(definition, Path.Combine(bed.Root, "download"), log.Enqueue);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Contains(log, l => l.StartsWith("WARNING:", StringComparison.Ordinal) && l.Contains(Runtime));
    }

    [Theory]
    [InlineData("MSI", "earlier.msi", false, false)]
    [InlineData("EXE", "earlier.exe", false, false)]
    [InlineData("MSI", "earlier.msi", false, true)]
    [InlineData("EXE", "earlier.exe", false, true)]
    [InlineData("MSIX", "earlier.msix", true, false)]
    public async Task AnMsixStageDropsTheInstallerThatAnEarlierStageOfAnotherTypeRecorded(string earlierType, string earlierFile, bool kept, bool readOnly)
    {
        using var bed = new AddFromInstallerTestBed();
        var installer = bed.Msix(signature: MsixFixture.SignatureBlob().P7x);
        var service = bed.Real();
        var review = await service.AnalyzeAsync(installer, new Progress<string>(), CancellationToken.None);
        var saved = await service.SaveAsync(review, new Services.AddFromInstaller.AddSaveOptions(DefinitionsFolder: bed.Definitions), CancellationToken.None);
        var definition = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(saved.FilePath))!;
        var staging = new StagingService(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(), new WrapperGeneratorService(), new ManifestService());
        var root = Path.Combine(bed.Root, "download");
        var first = await staging.StageAsync(definition, root);
        Assert.True(first.Success, first.ErrorMessage);

        var manifests = new ManifestService();
        var earlier = manifests.Read(first.ManifestPath!);
        earlier.InstallerType = earlierType;
        earlier.InstallerFile = earlierFile;
        var leftover = Path.Combine(first.ContentPath!, earlierFile);
        var unrecorded = Path.Combine(first.ContentPath!, "unrecorded.msi");
        File.WriteAllText(leftover, "earlier");
        File.WriteAllText(unrecorded, "other");
        if (readOnly) File.SetAttributes(leftover, FileAttributes.ReadOnly);
        manifests.Write(first.ManifestPath!, earlier);

        var second = await staging.StageAsync(definition, root);

        Assert.True(second.Success, second.ErrorMessage);
        Assert.Equal(kept, File.Exists(leftover));
        Assert.True(File.Exists(unrecorded));
        Assert.Equal(kept, manifests.Read(second.ManifestPath!).FileHashes!.Any(h => h.RelativePath == earlierFile));
    }

    // ---- named packages from a nested folder of an archive ---------------------------------------

    private string RuntimeArchive()
    {
        var path = Path.Combine(_dir, "redist.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in new[]
        {
            "MSIX/win10-x64/Microsoft.WindowsAppRuntime.1.7.msix", "MSIX/win10-x64/Microsoft.WindowsAppRuntime.DDLM.1.7.msix",
            "MSIX/win10-x64/Microsoft.WindowsAppRuntime.Main.1.7.msix", "MSIX/win10-x86/Microsoft.WindowsAppRuntime.1.7.msix",
            "WindowsAppRuntimeInstall-x64.exe"
        })
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(entry);
        }
        return path;
    }

    [Fact]
    public void AxCryptTakesOnlyTheFrameworkPackageOfTheNestedRuntimeFolder()
    {
        var def = DefinitionFixture.Load("axcrypt.json");
        var archive = Assert.Single(def.ExtraFiles!);
        var target = Path.Combine(_dir, "out");
        ExtraFileService.Validate(def);

        var written = ExtraFileService.ExtractDependencies(RuntimeArchive(), archive.ArchiveFolders!, target, archive.ArchivePath, archive.ArchiveFiles);

        Assert.Equal([@"x64\Microsoft.WindowsAppRuntime.1.7.msix", @"x86\Microsoft.WindowsAppRuntime.1.7.msix"], written);
        Assert.Equal("MSIX/win10-x64/Microsoft.WindowsAppRuntime.1.7.msix", File.ReadAllText(Path.Combine(target, "x64", "Microsoft.WindowsAppRuntime.1.7.msix")));
        Assert.Equal("MSIX/win10-x86/Microsoft.WindowsAppRuntime.1.7.msix", File.ReadAllText(Path.Combine(target, "x86", "Microsoft.WindowsAppRuntime.1.7.msix")));
        Assert.Equal(2, Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void ANamedPackageThatTheFolderDoesNotHoldStopsTheStage()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ExtraFileService.ExtractDependencies(
            RuntimeArchive(), ["x64"], Path.Combine(_dir, "out"), "MSIX/win10-{folder}", ["Microsoft.WindowsAppRuntime.1.8.msix"]));

        Assert.Contains("holds no Microsoft.WindowsAppRuntime.1.8.msix in the folder MSIX/win10-x64", ex.Message);
    }

    [Theory]
    [InlineData("../{folder}", "a.msix")]
    [InlineData("MSIX\\{folder}", "a.msix")]
    [InlineData("MSIX//{folder}", "a.msix")]
    [InlineData("MSIX/win10", "a.msix")]
    [InlineData("MSIX/{folder}", "a.exe")]
    [InlineData("MSIX/{folder}", "sub\\a.msix")]
    public void AFolderPathOrFileNameThatTheStageCannotUseIsRefused(string path, string file)
    {
        var def = new AppDefinition
        {
            Application = "Contoso",
            InstallerType = "MSIX",
            ExtraFiles =
            [
                new ExtraFileConfig
                {
                    Kind = ExtraFileService.DependencyArchive, FileName = "deps.zip", DownloadUrl = "https://example.test/deps.zip",
                    ArchiveFolders = ["x64", "arm64"], ArchivePath = path, ArchiveFiles = [file]
                }
            ]
        };

        Assert.Throws<InvalidOperationException>(() => ExtraFileService.Validate(def));
    }
}
