using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Scrapers;

// Definition test harness
// Usage:
//   TestHarness.exe [definitionsDir] [downloadRoot] [options]
//   --stage-only     Stage all definitions without testing
//   --test-only      Test already-staged definitions without re-staging
//   --check-only     Run version scrapers only (no downloads/installs);
//                    CSV report of resolved versions and scraper failures.
//   --app <name>     Test a single app (partial match on filename)
//   --install-mode <mode>  Stage with an install mode (CurrentUser or AllUsers) for a
//                    definition that declares SupportsInstallModes
//   --stage-inputs <file>  JSON with the operator settings a stage reads:
//                    { "LocalSourceFolders": { "<definition Id>": "<folder>" },
//                      "SideFiles": { "<side file key>": "<file>" },
//                      "InstallerSettings": { "<definition Id>": { "<key>": "<value>" } },
//                      "SigningPolicy": { <script signing policy fields> } }
//   --timeout <sec>  Per-app install timeout in seconds (default 300)
//   Exit code: 1 when any definition failed in any mode, 0 otherwise.
//
// Site data migration (Q-112c), live per-user locations (APP_PACKAGER_DATA_ROOT applies). Prints the report.
//   TestHarness.exe --site-migration plan|run [--json]     exit 1 when the run failed
//
// Server modes (no definitions directory; each exits 0 on success, 1 otherwise):
//   TestHarness.exe --wsus <operation> --server <name> [--port <n>] [--ssl]
//                    [--classification <name>] [--approval-group <group>] [--decline-superseded]
//     operations:
//       status                       Connection, API, account role, signing certificate
//       groups                       Computer group names
//       publish --content <folder>   Publish the staged folder's stage-manifest.json
//               [--support-url <url>]
//       list [--all]                 Locally published updates; --all adds other publishers
//       setstate --package <id>[,<id>] --action Approve|Decline|Expire|Remove [--group <group>]
//       catalog-import --ids <text>  Update ids or catalog links, one import each
//       create-selfsigned            Server creates a self-signed signing certificate
//       export-cer --out <file.cer>  Server signing certificate, DER
//       import-pfx --pfx <file.pfx>  Signing certificate from a PFX; the password is read
//                                    from the console (or the first line of redirected input)
//   TestHarness.exe --package-mecm <stagedContentFolder> --site <code> --provider <fqdn>
//                    --share <uncRoot> [--on-existing Skip|Overwrite|Fail] [--comment <text>]
//                    [--stage-inputs <file>]  (its SigningPolicy applies to the package step)
//     ConfigMgr application for an already staged folder with the settings the UI passes:
//     title from the manifest's title mode, the manifest's command overrides, default
//     condition templates, Nested content layout, 15/30 runtime minutes, signing off.

if (args.Contains("--site-migration"))
{
    var mode = args[Array.IndexOf(args, "--site-migration") + 1];
    var report = mode.Equals("run", StringComparison.OrdinalIgnoreCase) ? SiteDataMigration.Run() : SiteDataMigration.Plan();
    Console.WriteLine(args.Contains("--json") ? report.ToJson() : report.ToText());
    Environment.ExitCode = report.Outcome == "Failed" ? 1 : 0;
    return;
}

// Discover unmanaged software, the real DiscoveryService against a site database (Q-129 lab conditions).
//   TestHarness.exe --discover [--site <code>] [--provider <name>] [--server <sql>] [--database <db>] [--timeout <s>] [--encrypt] [--trust] [--test]
//     Prints the scan status, or the message the app would show, and exits 0 on success, 1 on a failure.
if (args.Contains("--discover"))
{
    string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
    var probe = new DiscoveryRequest(Arg("--site") ?? "", Arg("--provider") ?? "", Arg("--server") ?? "", Arg("--database") ?? "",
        [new DiscoveryPackager("7zip", "Igor Pavlov", "7-Zip", "7-Zip", "7-Zip", null, null)], ["7zip"], [],
        int.TryParse(Arg("--timeout"), out var seconds) ? seconds : 120, args.Contains("--encrypt"), args.Contains("--trust"), args.Contains("--test"));
    try
    {
        var result = await new DiscoveryService().ScanAsync(probe, CancellationToken.None);
        Console.WriteLine("OK: " + result.StatusText);
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAILED: " + ex.GetType().Name + ": " + ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}

if (LabModes.Handles(args))
{
    Environment.ExitCode = await LabModes.RunAsync(args);
    return;
}

var defsDir = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : @"C:\temp\test-harness\Definitions";
var downloadRoot = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : @"C:\temp\ap";
var stageOnly = args.Contains("--stage-only");
var testOnly = args.Contains("--test-only");
var checkOnly = args.Contains("--check-only");
var appFilter = args.Contains("--app") ? args[Array.IndexOf(args, "--app") + 1] : null;
var installMode = args.Contains("--install-mode") ? args[Array.IndexOf(args, "--install-mode") + 1] : null;
var stageInputsFile = args.Contains("--stage-inputs") ? HarnessStageInputs.Load(args[Array.IndexOf(args, "--stage-inputs") + 1]) : null;
var timeoutSec = args.Contains("--timeout") ? int.Parse(args[Array.IndexOf(args, "--timeout") + 1]) : 300;

Console.WriteLine($"App Packager Desktop test harness");
Console.WriteLine($"Definitions: {defsDir}");
Console.WriteLine($"Download root: {downloadRoot}");
Console.WriteLine($"Mode: {(stageOnly ? "stage-only" : testOnly ? "test-only" : "full")}");
Console.WriteLine($"Per-app timeout: {timeoutSec}s");
Console.WriteLine("Install context: the account that runs this tool; machine-wide installs need an elevated run.");
if (appFilter != null) Console.WriteLine($"Filter: {appFilter}");
Console.WriteLine();

var scrapers = new ScraperRegistry();
var downloadService = new DownloadService();
var msiService = new MsiInspectionService();
var wrapperService = new WrapperGeneratorService();
var manifestService = new ManifestService();
ArchiveExtractionService? archiveService = null;
InstallerIdentificationService? installerIdService = null;
IconExtractionService? iconService = null;

try { archiveService = new ArchiveExtractionService(); } catch { Console.WriteLine("WARNING: 7z not found"); }
if (archiveService != null)
{
    installerIdService = new InstallerIdentificationService(archiveService, msiService);
    iconService = new IconExtractionService(archiveService);
}

var historyService = new VersionHistoryService();
var stagingService = new StagingService(scrapers, downloadService, msiService, wrapperService, manifestService, installerIdService, iconService);
var testRunner = new DefinitionTestRunner(historyService);

var defFiles = Directory.GetFiles(defsDir, "*.json");
if (appFilter != null)
    defFiles = defFiles.Where(f => Path.GetFileName(f).Contains(appFilter, StringComparison.OrdinalIgnoreCase)).ToArray();

// Runtimes install first: later installers fail without them.
int PrereqPriority(string path)
{
    var name = Path.GetFileName(path).ToLowerInvariant();
    if (name.Contains("msvcruntimes")) return 0;
    if (name.Contains("dotnet8") || name.Contains("dotnet9")) return 1;
    if (name.Contains("aspnet")) return 2;
    return 10;
}
defFiles = defFiles.OrderBy(PrereqPriority).ThenBy(f => Path.GetFileName(f)).ToArray();

Console.WriteLine($"Definitions to process: {defFiles.Length}");
Console.WriteLine();

// --check-only: scraper sweep, no downloads or installs. Skip list does
// not apply — every definition's version source gets validated.
if (checkOnly)
{
    var checkCsv = Path.Combine(downloadRoot, $"definition-check-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
    Directory.CreateDirectory(downloadRoot);
    await File.WriteAllTextAsync(checkCsv, "App,Result,Version,Error\n");
    var okCount = 0; var failCount = 0;
    foreach (var defFile in defFiles)
    {
        var name = Path.GetFileName(defFile);
        try
        {
            var def = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(defFile),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            def.SourcePath = defFile;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var version = await stagingService.GetLatestVersionAsync(def, ct: cts.Token);
            if (string.IsNullOrWhiteSpace(version))
            {
                failCount++;
                Console.WriteLine($"FAIL: {name} — scraper returned no version");
                await File.AppendAllTextAsync(checkCsv, $"{name},FAIL,,scraper returned no version\n");
            }
            else
            {
                okCount++;
                Console.WriteLine($"OK:   {name} -> {version}");
                await File.AppendAllTextAsync(checkCsv, $"{name},OK,{version},\n");
            }
        }
        catch (Exception ex)
        {
            failCount++;
            var msg = ex.Message.Replace(',', ';').Replace('\n', ' ').Replace('\r', ' ');
            Console.WriteLine($"FAIL: {name} — {msg}");
            await File.AppendAllTextAsync(checkCsv, $"{name},FAIL,,{msg}\n");
        }
    }
    Console.WriteLine();
    Console.WriteLine($"Check complete: {okCount} OK, {failCount} FAIL. Report: {checkCsv}");
    Environment.ExitCode = failCount > 0 ? 1 : 0;
    return;
}

var skipList = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "teams.json", "foxitreader.json", "filezilla.json", "vmwaretools.json",
    "Dotnet10x64.json",
    "vs2026.json", "vs2026community.json",
    "7zip.json" // Harness dependency — 7z.exe must remain installed for other apps to stage
};

// One row is appended per phase, so an interrupted run keeps the rows it wrote.
var resultsPath = Path.Combine(downloadRoot, $"test-results-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
Directory.CreateDirectory(downloadRoot);
await File.WriteAllTextAsync(resultsPath, "App,Phase,Result,DurationMs\n");

var passed = 0;
var failed = 0;
var skipped = 0;

foreach (var defFile in defFiles.OrderBy(f => Path.GetFileName(f)))
{
    var fileName = Path.GetFileName(defFile);
    if (skipList.Contains(fileName))
    {
        Console.WriteLine($"SKIP: {fileName} (deferred)");
        skipped++;
        continue;
    }

    AppDefinition def;
    try
    {
        var json = File.ReadAllText(defFile);
        def = JsonSerializer.Deserialize<AppDefinition>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        def.SourcePath = defFile;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"FAIL: {fileName} — JSON parse: {ex.Message}");
        await File.AppendAllTextAsync(resultsPath, $"\"{fileName}\",\"Parse\",\"FAIL: {ex.Message}\",0\n");
        failed++;
        continue;
    }

    Console.WriteLine($"=== {def.Application} ({fileName}) ===");

    string? stagedContentPath = null;
    if (!testOnly)
    {
        Console.Write("  Stage: ");
        try
        {
            using var stageCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            var stageResult = await stagingService.StageAsync(def, downloadRoot, msg => { }, stageCts.Token,
                settingsValues: stageInputsFile?.SettingsFor(def), installMode: installMode, inputs: stageInputsFile?.InputsFor(def));
            if (!stageResult.Success)
            {
                Console.WriteLine($"FAIL — {stageResult.ErrorMessage}");
                await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Stage\",\"FAIL: {stageResult.ErrorMessage}\",0\n");
                failed++;
                continue;
            }
            stagedContentPath = stageResult.ContentPath;
            Console.WriteLine($"OK → {stagedContentPath}");
            await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Stage\",\"PASS\",0\n");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("TIMEOUT");
            await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Stage\",\"TIMEOUT\",{timeoutSec * 1000}\n");
            failed++;
            continue;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ERROR — {ex.Message}");
            await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Stage\",\"ERROR: {ex.Message}\",0\n");
            failed++;
            continue;
        }
    }

    if (stageOnly)
    {
        passed++;
        Console.WriteLine();
        continue;
    }

    if (stagedContentPath == null)
    {
        var manifests = Directory.GetFiles(downloadRoot, "stage-manifest.json", SearchOption.AllDirectories);
        foreach (var m in manifests)
        {
            try
            {
                var mContent = JsonSerializer.Deserialize<StageManifest>(File.ReadAllText(m),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (mContent?.AppName?.Contains(def.Application, StringComparison.OrdinalIgnoreCase) == true)
                {
                    stagedContentPath = Path.GetDirectoryName(m);
                    break;
                }
            }
            catch { }
        }
    }

    if (stagedContentPath == null || !File.Exists(Path.Combine(stagedContentPath, "stage-manifest.json")))
    {
        Console.WriteLine("  Test: SKIP — no staged content found");
        await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Test\",\"SKIP: no staged content\",0\n");
        skipped++;
        Console.WriteLine();
        continue;
    }

    var manifest = JsonSerializer.Deserialize<StageManifest>(
        File.ReadAllText(Path.Combine(stagedContentPath, "stage-manifest.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    Console.Write("  Test: ");
    try
    {
        using var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
        var testResult = await testRunner.RunAsync(stagedContentPath, manifest, def,
            msg => Console.WriteLine($"    {msg}"), testCts.Token);

        await File.AppendAllTextAsync(resultsPath,
            $"\"{def.Application}\",\"Install\",\"{testResult.InstallResult}\",{testResult.DurationMs ?? 0}\n" +
            $"\"{def.Application}\",\"Detect\",\"{testResult.DetectResult}\",0\n" +
            $"\"{def.Application}\",\"Uninstall\",\"{testResult.UninstallResult}\",0\n" +
            $"\"{def.Application}\",\"Clean\",\"{testResult.CleanResult}\",0\n");

        if (testResult.OverallResult == "PASS") passed++;
        else
        {
            failed++;
            Console.WriteLine($"  FAILED: {testResult.OverallResult}");
        }
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("TIMEOUT");
        await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Test\",\"TIMEOUT\",{timeoutSec * 1000}\n");
        failed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"ERROR — {ex.Message}");
        await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"Test\",\"ERROR: {ex.Message}\",0\n");
        failed++;
    }

    if (IsRebootPending())
    {
        Console.WriteLine("  *** REBOOT PENDING — subsequent installs may fail with 1603 ***");
        await File.AppendAllTextAsync(resultsPath, $"\"{def.Application}\",\"RebootPending\",\"WARNING\",0\n");
    }

    Console.WriteLine();
}

Console.WriteLine("═══════════════════════════════════════════════");
Console.WriteLine($"TOTAL: {defFiles.Length} | PASSED: {passed} | FAILED: {failed} | SKIPPED: {skipped}");
Console.WriteLine($"Results: {resultsPath}");

historyService.Dispose();
Environment.ExitCode = failed > 0 ? 1 : 0;

static bool IsRebootPending()
{
    try
    {
        using var cbs = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        if (cbs != null) return true;

        using var wu = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        if (wu != null) return true;

        using var pfro = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Session Manager");
        if (pfro != null)
        {
            var val = pfro.GetValue("PendingFileRenameOperations");
            if (val is string[] arr && arr.Length > 0) return true;
        }

        return false;
    }
    catch { return false; }
}
