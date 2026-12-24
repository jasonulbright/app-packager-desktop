using System.Diagnostics;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Inventory;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerEngine.Tests.InstallerAnalysis;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// Flow F05: the command-line build stages a custom definition from a local installer folder.
/// The door is the built AppPackagerBuild.exe, started as a child process with a time limit.
/// The effects are the exit code, stage-manifest.json with the MSI version and the file hashes,
/// a sealed build record, and a succeeded Stage operation in the application inventory.
/// No ConfigMgr site is used.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class CommandLineStageTests : IDisposable
{
    private const string ApplicationId = "custom:contosoreporting";
    private const string ProductVersion = "7.2.1";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-cli-stage-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];

    public CommandLineStageTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, WorkbenchPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Environment.SetEnvironmentVariable(WorkbenchPaths.DataRootVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        Directory.CreateDirectory(AppDataPaths.Root);
        // Settings with no site code and no share, as a first run that is finished: the stage needs no ConfigMgr site.
        File.WriteAllText(SettingsService.SettingsPath, new JsonObject
        {
            ["SiteCode"] = "",
            ["SiteCodeSaved"] = true,
            ["ProviderMachine"] = "",
            ["FileShareRoot"] = "",
            ["FirstRunCompleted"] = true
        }.ToJsonString());
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        TestCleanup.DeleteDirectory(_root);
    }

    private static string BuildExe => Path.Combine(AppContext.BaseDirectory, "AppPackagerBuild.exe");

    private string WriteInstaller(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "ContosoReporting_x64.msi");
        using (var b = new TestMsiBuilder(path))
        {
            b.Property("ProductCode", "{3B7D5E21-9C44-4A18-B6F0-52D1E8A47C93}")
             .Property("ProductName", "Contoso Reporting Service")
             .Property("Manufacturer", "Contoso Ltd")
             .Property("ProductVersion", ProductVersion)
             .Property("UpgradeCode", "{8E2F6A10-5B3D-4C77-9A41-D0C6B7E15F28}")
             .Property("ALLUSERS", "1");
            b.Template("x64;1033");
        }
        return path;
    }

    private void WriteDefinition()
    {
        var definitions = Path.Combine(WorkbenchPaths.DefaultDataRoot, "definitions");
        Directory.CreateDirectory(definitions);
        File.WriteAllText(Path.Combine(definitions, "contoso-reporting.json"), new JsonObject
        {
            ["Schema"] = 1,
            ["Id"] = "contosoreporting",
            ["Vendor"] = "Contoso Ltd",
            ["Application"] = "Contoso Reporting Service",
            ["Architecture"] = "x64",
            ["InstallerType"] = "MSI",
            ["InstallerFramework"] = "NativeMSI",
            ["VersionScraper"] = new JsonObject { ["Type"] = "LocalFile" },
            ["DownloadUrl"] = "",
            ["InstallerFileName"] = "ContosoReporting.msi",
            ["LocalSource"] = new JsonObject
            {
                ["Mode"] = "Required",
                ["Filter"] = "ContosoReporting*.msi",
                ["VersionFromFile"] = true,
                ["RequireSignature"] = false
            },
            ["InstallArgs"] = "/qn /norestart",
            ["UninstallArgs"] = "/x {ProductCode} /qn /norestart",
            ["Detection"] = new JsonObject
            {
                ["Type"] = "ArpEntry",
                ["ArpEntry"] = new JsonObject
                {
                    ["View"] = "Both",
                    ["DisplayNamePrefix"] = "Contoso Reporting Service",
                    ["WindowsInstaller"] = true,
                    ["Version"] = "{version}"
                }
            }
        }.ToJsonString());
    }

    [Fact]
    public async Task StageFromALocalMsiFolderExitsZeroAndLeavesTheManifestTheBuildRecordAndTheInventoryRow()
    {
        Assert.True(File.Exists(BuildExe), $"The build program is not beside the tests: {BuildExe}");
        var downloadRoot = Path.Combine(_root, "dl");
        var localSource = Path.Combine(_root, "installers");
        var msi = WriteInstaller(localSource);
        WriteDefinition();

        var start = new ProcessStartInfo(BuildExe)
        {
            WorkingDirectory = _root
        };
        foreach (var argument in new[]
        {
            "--application", "contoso-reporting.json", "--stage",
            "--data-root", _root, "--download-root", downloadRoot,
            "--local-source-folder", localSource, "--log-folder", Path.Combine(_root, "logs")
        })
            start.ArgumentList.Add(argument);

        var run = await BoundedChild.RunAsync(start, TimeSpan.FromMinutes(3));

        Assert.True(run.ExitCode == 0, $"Exit code {run.ExitCode}. Output: {run.StdOut} Errors: {run.StdErr}");

        var manifestPath = Assert.Single(Directory.GetFiles(downloadRoot, "stage-manifest.json", SearchOption.AllDirectories));
        var manifest = new ManifestService().Read(manifestPath);
        Assert.Equal(ProductVersion, manifest.SoftwareVersion);
        Assert.Equal(ProductVersion, Path.GetFileName(Path.GetDirectoryName(manifestPath)));
        Assert.Equal("MSI", manifest.InstallerType);
        var stagedMsi = Path.Combine(Path.GetDirectoryName(manifestPath)!, manifest.InstallerFile);
        Assert.True(File.Exists(stagedMsi), stagedMsi);
        Assert.Equal(StagingService.ComputeSha256(msi), StagingService.ComputeSha256(stagedMsi), ignoreCase: true);
        var hashes = Assert.IsType<StageFileHash[]>(manifest.FileHashes);
        var installerHash = Assert.Single(hashes, h => string.Equals(h.RelativePath, manifest.InstallerFile, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(StagingService.ComputeSha256(msi), installerHash.Sha256, ignoreCase: true);

        var store = WorkbenchStore.Open();
        var records = BuildRecords.List(store.DataRoot, ApplicationId);
        var record = Assert.Single(records);
        Assert.Equal(ProductVersion, record["SoftwareVersion"]?.GetValue<string>());
        Assert.Equal(manifest.BuildId, record["BuildId"]?.GetValue<string>());

        var operations = new ApplicationInventoryService().GetOperations("contosoreporting");
        var stage = Assert.Single(operations, o => o.Kind == "Stage");
        Assert.Equal(InventoryOutcome.Succeeded, stage.Outcome);
        Assert.NotNull(stage.FinishedAt);
    }
}
