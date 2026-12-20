using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 11 (R1 to R10). R1: the owner-name scan needs names and the capture stops without them. R2: the manifest holds the hash of each PNG. R3 and R4: the lab guard is
/// proved by reading the scripts as syntax trees. R5: one constant for each share example. R6: the check box verb in all its forms. R7: the console image is read from the console buffer.
/// R8: no machine name that the builder does not ship. R9: the files that two tests need are inputs of the build, and the test that needs the history is skipped with a reason.
/// R10: a capture run with a finding ends with a failure.
/// </summary>
public class TooltipReview11Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string Capture(string name) => Path.Combine(Root(), "tools", "guide-capture", name);

    private static string LabTools(string name) => Path.Combine(Root(), "tools", "lab-tests", name);

    private static Task<(int Exit, string Output)> Ps(string command) => LabSuiteFreshBuildTests.Powershell(command);

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    // ----------------------------------------------------------------------------------------------------------------- R1

    /// <summary>The state of a lab machine with no owner name: no variable, no names file, and a computer name that is a lab machine (so the local names are not taken).</summary>
    private const string NoOwner = "$env:COMPUTERNAME = 'CLIENT01'; $env:GUIDE_OWNER_NAMES = ''; $env:GUIDE_OWNER_NAMES_FILE = 'C:\\no\\such\\owner-names.txt'; ";

    private static string Asserts(string scan) =>
        $". '{scan}'; try {{ Assert-OwnerNamesConfigured; 'PASSED' }} catch {{ 'STOPPED: ' + $_.Exception.Message; exit 3 }}";

    [Fact]
    public async Task AScanWithNoOwnerNameStopsInsteadOfCheckingNothing()
    {
        var (exit, output) = await Ps(NoOwner + Asserts(Capture("IdentifierScan.ps1")));
        Assert.Equal(3, exit);
        Assert.Contains("STOPPED: No owner name is configured", output, StringComparison.Ordinal);
        Assert.DoesNotContain("PASSED", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOwnerNamesCanComeFromTheVariableTheNamesFileOrTheLocalComputer()
    {
        var folder = Directory.CreateTempSubdirectory("apd-owner-").FullName;
        try
        {
            var file = Path.Combine(folder, "names.txt");
            File.WriteAllLines(file, ["zzFileOwner", "second|third"]);
            var scan = Capture("IdentifierScan.ps1");
            // The variable.
            var (e1, o1) = await Ps(NoOwner + $"$env:GUIDE_OWNER_NAMES = 'zzVariableOwner'; . '{scan}'; (Get-OwnerNames) -join ','");
            Assert.True(e1 == 0 && o1.Trim() == "zzVariableOwner", o1);
            // The names file (one name on a line, or several separated by | or ;).
            var (e2, o2) = await Ps(NoOwner + $"$env:GUIDE_OWNER_NAMES_FILE = '{file}'; . '{scan}'; (Get-OwnerNames) -join ','");
            Assert.True(e2 == 0 && o2.Trim() == "second,third,zzFileOwner", o2);
            // The local computer when it is no lab machine.
            var (e3, o3) = await Ps(NoOwner + $"$env:COMPUTERNAME = 'DEVBOX01'; $env:USERNAME = 'someone'; . '{scan}'; (Get-OwnerNames) -join ','");
            Assert.True(e3 == 0 && o3.Contains("DEVBOX01", StringComparison.Ordinal) && o3.Contains("someone", StringComparison.Ordinal), o3);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task TheHarnessWritesTheOwnerNamesToTheNamesFileOfTheLabMachineAndRemovesThem()
    {
        var folder = Directory.CreateTempSubdirectory("apd-owner-").FullName;
        try
        {
            var file = Path.Combine(folder, "published.txt");
            // A stand-in for Invoke-Command that runs the block here, so the function runs without a remote session.
            var body = $"$env:GUIDE_OWNER_NAMES_FILE = '{file}'; $env:GUIDE_OWNER_NAMES = 'zzHarnessOwner'; $env:COMPUTERNAME = 'DEVBOX01'; $env:USERNAME = 'someone'; . '{Capture("IdentifierScan.ps1")}'; "
                + "function Invoke-Command { param($Session, $ScriptBlock, $ArgumentList) $a = @($ArgumentList); & $ScriptBlock @a }; "
                + $"$path = Publish-OwnerNames 'session' -File '{file}'; if ($path -ne '{file}') {{ throw 'path' }}; $text = Get-Content -LiteralPath '{file}'; "
                + "if ($text -notcontains 'zzHarnessOwner') { throw 'name missing' }; if ($text -notcontains 'DEVBOX01' -or $text -notcontains 'someone') { throw 'local names missing' }; "
                + $"Remove-OwnerNames 'session'; if (Test-Path -LiteralPath '{file}') {{ throw 'not removed' }}; 'DONE'";
            var (exit, output) = await Ps("$ErrorActionPreference = 'Stop'; " + body);
            Assert.True(exit == 0 && output.Contains("DONE", StringComparison.Ordinal), output);
        }
        finally { Directory.Delete(folder, recursive: true); }

        // The harness of the development computer calls both functions: the names go to the lab machine before the command runs and the cleanup removes them.
        var run = Read("tools/lab-tests/Run-InSession.ps1");
        Assert.Contains("Publish-OwnerNames $session", run, StringComparison.Ordinal);
        Assert.True(run.IndexOf("Publish-OwnerNames $session", StringComparison.Ordinal) < run.IndexOf("Register-ScheduledTask", StringComparison.Ordinal), "The names are written before the task starts.");
        Assert.Contains("Remove-Item -LiteralPath $ownerFile", run, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDriverStopsTheCaptureWhenNoOwnerNameIsKnown()
    {
        // Assert-NoIdentifierOnScreen is the check of every Save-Shot. With no owner name it stops before it reads the screen.
        var (exit, output) = await Ps(NoOwner + $". '{Capture("ApdUiDriver.ps1")}'; try {{ $null = Assert-NoIdentifierOnScreen; 'PASSED' }} catch {{ 'STOPPED: ' + $_.Exception.Message; exit 3 }}");
        Assert.Equal(3, exit);
        Assert.Contains("STOPPED: No owner name is configured", output, StringComparison.Ordinal);
        // The scan of the text of a console stops the same way.
        var driver = Read("tools/guide-capture/ApdUiDriver.ps1");
        var save = driver[driver.IndexOf("function Save-Shot", StringComparison.Ordinal)..];
        Assert.True(save.IndexOf("Assert-OwnerNamesConfigured", StringComparison.Ordinal) is > 0 and var at && at < save.IndexOf("CopyFromScreen", StringComparison.Ordinal));
        // The scripts that collect and scan the images stop the same way.
        Assert.Contains("Assert-OwnerNamesConfigured", Read("tools/guide-capture/Update-ImageTextManifest.ps1"), StringComparison.Ordinal);
        Assert.Contains("Assert-OwnerNamesConfigured", Read("tools/guide-capture/Find-ImageIdentifiers.ps1"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("C:\\Users\\jdoe\\AppData\\Local\\AppPackager", true)]
    [InlineData("C:\\Users\\LabAdmin\\AppData\\Local\\AppPackager", false)]
    [InlineData("C:\\Users\\S-1-5-21-1-2-3-4\\a", true)]
    public async Task TheScanOfTheScreenTextsUsesTheUsersFolderPatternSoAUserPathOtherThanTheLabAccountStopsTheCapture(string path, bool stops)
    {
        // A name that is on no list still stops the capture when it stands in a path under Users: the scan needs no owner name for it.
        var mock = $"function Get-ApdScreenTexts {{ @([pscustomobject]@{{ Text = '{path}'; Type = 'Text'; X = 1; Y = 1; W = 5; H = 5 }}) }}";
        var (exit, output) = await Ps($"$env:COMPUTERNAME = 'CLIENT01'; $env:GUIDE_OWNER_NAMES = 'zzOwnerName'; . '{Capture("ApdUiDriver.ps1")}'; {mock}; "
            + "try { $null = Assert-NoIdentifierOnScreen; 'PASSED' } catch { 'STOPPED: ' + $_.Exception.Message; exit 3 }");
        if (stops)
        {
            Assert.Equal(3, exit);
            Assert.Contains("STOPPED: An identifier (", output, StringComparison.Ordinal);
            Assert.Contains("UsersFolder", output, StringComparison.Ordinal);
        }
        else Assert.True(exit == 0 && output.Contains("PASSED", StringComparison.Ordinal), output);
    }

    [Fact]
    public async Task TheOcrScanStopsWithExitCode2WhenNoOwnerNameIsKnown()
    {
        var folder = Directory.CreateTempSubdirectory("apd-ocr-").FullName;
        try
        {
            using (var bitmap = new System.Drawing.Bitmap(40, 20)) bitmap.Save(Path.Combine(folder, "blank.png"), System.Drawing.Imaging.ImageFormat.Png);
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Capture("Find-ImageIdentifiers.ps1"), "-Folder", folder, "-AllowNoManifest" }) start.ArgumentList.Add(a);
            start.Environment["COMPUTERNAME"] = "CLIENT01";
            start.Environment["GUIDE_OWNER_NAMES"] = "";
            start.Environment["GUIDE_OWNER_NAMES_FILE"] = @"C:\no\such\owner-names.txt";
            using var process = System.Diagnostics.Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.Equal(2, process.ExitCode);
            Assert.Contains("No owner name is configured", output, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// The recorded image texts hold no identifier, and this test needs no owner name and no names file. The scan reads the names of the owner from the variable GUIDE_OWNER_NAMES, from the names file of the
    /// run, and (on a computer that is no lab machine) from the local profile and computer name. A lab machine that holds none of them, such as CLIENT01 in a run that did not come from the harness
    /// Run-InSession.ps1, still scans for the other kinds (a SID, a machine name that the public builder does not ship, the pattern of GUIDE_DENY_NAMES); with names, the owner kind runs too.
    /// A finding names the entry and the kind and the length of the text, never the text.
    /// </summary>
    /// <summary>
    /// Writes the rows as JSON, runs the identifier scan over them in Windows PowerShell and returns the lines that start with FOUND, the kinds of pattern that ran and the number of rows checked.
    /// <paramref name="setup"/> is PowerShell text that runs before the scan (a test sets a variable of the scan there).
    /// </summary>
    private static async Task<(int Exit, string Output, List<string> Found, string[] Kinds, int Checked)> ScanTexts(IReadOnlyCollection<(string Name, string Text)> texts, string setup = "")
    {
        var folder = Directory.CreateTempSubdirectory("apd-texts-").FullName;
        try
        {
            var rows = new JsonArray();
            foreach (var (name, text) in texts) rows.Add(new JsonObject { ["Name"] = name, ["Text"] = text });
            var file = Path.Combine(folder, "texts.json");
            File.WriteAllText(file, rows.ToJsonString());
            var (exit, output) = await Ps($"$ErrorActionPreference = 'Stop'; {setup} . '{Capture("IdentifierScan.ps1")}'; $patterns = Get-IdentifierPatterns; "
                + $"$parsed = Get-Content -LiteralPath '{file}' -Raw -Encoding UTF8 | ConvertFrom-Json; $rows = @($parsed | ForEach-Object {{ $_ }}); "
                + "foreach ($r in $rows) { $kinds = @(Find-IdentifierKinds ([string]$r.Text) $patterns); if ($kinds.Count -gt 0) { 'FOUND ' + $r.Name + ': ' + ($kinds -join ',') + ' in a text of ' + ([string]$r.Text).Length + ' characters' } }; "
                + "'KINDS ' + (@($patterns | ForEach-Object { $_.Kind }) -join ','); 'CHECKED ' + $rows.Count");
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var kinds = lines.Where(l => l.StartsWith("KINDS ", StringComparison.Ordinal)).Select(l => l["KINDS ".Length..]).SingleOrDefault() ?? "";
            var count = lines.Where(l => l.StartsWith("CHECKED ", StringComparison.Ordinal)).Select(l => int.Parse(l["CHECKED ".Length..], System.Globalization.CultureInfo.InvariantCulture)).SingleOrDefault(-1);
            return (exit, output, lines.Where(l => l.StartsWith("FOUND ", StringComparison.Ordinal)).Distinct().ToList(), kinds.Split(',', StringSplitOptions.RemoveEmptyEntries), count);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// The recorded image texts hold no identifier, and this test needs no owner name and no names file. The scan reads the names of the owner from the variable GUIDE_OWNER_NAMES, from the names file of the
    /// run, and (on a computer that is no lab machine) from the local profile and computer name. A lab machine that holds none of them, such as CLIENT01 in a run that did not come from the harness
    /// Run-InSession.ps1, still scans for the other kinds (a SID, a machine name that the public builder does not ship, the pattern of GUIDE_DENY_NAMES); with names, the owner kind runs too.
    /// A finding names the entry and the kind and the length of the text, never the text.
    /// </summary>
    [Fact]
    public async Task TheRecordedImageTextsHoldNoIdentifierWhetherOrNotThisRunKnowsTheOwnerNames()
    {
        var texts = new List<(string, string)>();
        foreach (var entry in JsonDocument.Parse(Read("docs/images/text-manifest.json")).RootElement.EnumerateObject())
            foreach (var text in entry.Value.GetProperty("Texts").EnumerateArray())
                texts.Add((entry.Name, text.GetString() ?? ""));
        Assert.NotEmpty(texts);
        var (exit, output, found, kinds, count) = await ScanTexts(texts);
        Assert.Equal(0, exit);
        Assert.Equal(texts.Count, count);
        // The kinds that ran are in the output, so a reader sees what the scan covered; the two kinds that need no name always run.
        Assert.Contains("Sid", kinds);
        Assert.Contains("NonBuilderName", kinds);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GUIDE_OWNER_NAMES"))) Assert.Contains("Owner", kinds);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GUIDE_DENY_NAMES"))) Assert.Contains("Deny", kinds);
        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found) + Environment.NewLine + "Kinds that ran: " + string.Join(",", kinds));
    }

    [Fact]
    public async Task TheSameScanFindsAPlantedSidAMachineNameThatTheBuilderDoesNotShipAndAnOwnerNameInSyntheticRows()
    {
        var planted = new List<(string, string)>
        {
            ("planted-sid.png", "Profile S-1-5-21-1-2-3-4 loaded"),
            ("planted-machine.png", "Connected to CLIENT02 now"),
            ("planted-owner.png", "Signed in as zzPlantedOwner today"),
            ("clean.png", "Connected to CM01 as CONTOSO\\labadmin"),
        };
        var (exit, output, found, kinds, count) = await ScanTexts(planted, "$env:GUIDE_OWNER_NAMES = 'zzPlantedOwner';");
        Assert.Equal(0, exit);
        Assert.Equal(planted.Count, count);
        Assert.Contains("Owner", kinds);
        Assert.Single(found, f => f.StartsWith("FOUND planted-sid.png: Sid ", StringComparison.Ordinal));
        Assert.Single(found, f => f.StartsWith("FOUND planted-machine.png: NonBuilderName ", StringComparison.Ordinal));
        Assert.Single(found, f => f.StartsWith("FOUND planted-owner.png: Owner ", StringComparison.Ordinal));
        Assert.DoesNotContain(found, f => f.Contains("clean.png", StringComparison.Ordinal));
        // The finding shows the length of the text and never the text.
        Assert.DoesNotContain("zzPlantedOwner", string.Join("\n", found), StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- R2

    [Fact]
    public void EveryManifestEntryHoldsTheHashOfTheImageThatItDescribes()
    {
        var bad = new List<string>();
        foreach (var entry in JsonDocument.Parse(Read("docs/images/text-manifest.json")).RootElement.EnumerateObject())
        {
            var png = Path.Combine(Root(), "docs", "images", entry.Name);
            if (!File.Exists(png)) { bad.Add($"{entry.Name}: no image"); continue; }
            if (!entry.Value.TryGetProperty("Sha256", out var hash) || string.IsNullOrWhiteSpace(hash.GetString())) { bad.Add($"{entry.Name}: no hash"); continue; }
            if (!string.Equals(hash.GetString(), Sha256(png), StringComparison.OrdinalIgnoreCase)) bad.Add($"{entry.Name}: the image is not the image that the texts describe");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    private static async Task<(int Exit, string Output)> Collect(string folder, string arguments)
    {
        var script = Capture("Update-ImageTextManifest.ps1");
        return await Ps($"$env:GUIDE_OWNER_NAMES = 'zzOwnerName'; $ErrorActionPreference = 'Stop'; try {{ $global:LASTEXITCODE = 0; & '{script}' {arguments}; 'EXIT ' + $LASTEXITCODE }} catch {{ 'THROWN: ' + $_.Exception.Message; exit 3 }}");
    }

    private static string Sidecar(string name, string hash, string text) =>
        JsonSerializer.Serialize(new { Image = name, Sha256 = hash, Captured = "2026-12-07T10:00:00", Texts = new[] { text } });

    [Fact]
    public async Task TheManifestTakesASidecarOnlyForTheImageWhoseHashItHoldsAndFindsAnImageThatChanged()
    {
        var folder = Directory.CreateTempSubdirectory("apd-manifest-").FullName;
        try
        {
            var images = Path.Combine(folder, "images");
            var run = Path.Combine(folder, "run", "light");
            Directory.CreateDirectory(images);
            Directory.CreateDirectory(run);
            var png = Path.Combine(images, "a.png");
            File.WriteAllText(png, "first picture");
            var manifest = Path.Combine(images, "text-manifest.json");
            var arguments = $"-Source '{Path.Combine(folder, "run")}' -Images '{images}'";

            // A sidecar of another picture: refused, no manifest.
            File.WriteAllText(Path.Combine(run, "a.png.uia.json"), Sidecar("a.png", "00".PadRight(64, '0'), "Ready"));
            var (e1, o1) = await Collect(folder, arguments);
            Assert.True(e1 == 3 && o1.Contains("describes another file", StringComparison.Ordinal), o1);
            Assert.False(File.Exists(manifest));

            // A sidecar with no hash: refused.
            File.WriteAllText(Path.Combine(run, "a.png.uia.json"), JsonSerializer.Serialize(new { Image = "a.png", Captured = "2026-12-07T10:00:00", Texts = new[] { "Ready" } }));
            var (e2, o2) = await Collect(folder, arguments);
            Assert.True(e2 == 3 && o2.Contains("holds no hash", StringComparison.Ordinal), o2);

            // The sidecar of this picture: taken, and the entry holds the hash.
            File.WriteAllText(Path.Combine(run, "a.png.uia.json"), Sidecar("a.png", Sha256(png), "Ready"));
            var (e3, o3) = await Collect(folder, arguments);
            Assert.True(e3 == 0 && o3.Contains("EXIT 0", StringComparison.Ordinal), o3);
            var entry = JsonDocument.Parse(File.ReadAllText(manifest)).RootElement.GetProperty("a.png");
            Assert.Equal(Sha256(png), entry.GetProperty("Sha256").GetString(), ignoreCase: true);

            // The picture is replaced later (a hand edit, a recapture whose sidecar was not collected): the entry no longer describes it.
            File.WriteAllText(png, "second picture");
            var (e4, o4) = await Collect(folder, $"-Source @() -Images '{images}'");
            Assert.True(e4 == 0 && o4.Contains("EXIT 1", StringComparison.Ordinal) && o4.Contains("a.png", StringComparison.Ordinal) && o4.Contains("differs", StringComparison.Ordinal), o4);

            // An entry with no hash (a manifest of an earlier capture): refused; -Baseline writes the hash of the file once, for an image that was written when its texts were captured.
            File.WriteAllText(manifest, JsonSerializer.Serialize(new Dictionary<string, object> { ["a.png"] = new { Captured = "2026-12-07T10:00:00", Texts = new[] { "Ready" } } }));
            File.SetLastWriteTime(png, new DateTime(2026, 12, 7, 10, 0, 30));
            var (e5, o5) = await Collect(folder, $"-Source @() -Images '{images}'");
            Assert.True(e5 == 0 && o5.Contains("EXIT 1", StringComparison.Ordinal), o5);
            var (e6, o6) = await Collect(folder, $"-Source @() -Images '{images}' -Baseline");
            Assert.True(e6 == 0 && o6.Contains("EXIT 0", StringComparison.Ordinal), o6);
            Assert.Equal(Sha256(png), JsonDocument.Parse(File.ReadAllText(manifest)).RootElement.GetProperty("a.png").GetProperty("Sha256").GetString(), ignoreCase: true);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheDriverWritesTheHashOfTheImageIntoTheSidecar()
    {
        var driver = Read("tools/guide-capture/ApdUiDriver.ps1");
        var write = driver[driver.IndexOf("function Write-ImageTexts", StringComparison.Ordinal)..driver.IndexOf("function Save-Shot", StringComparison.Ordinal)];
        Assert.Contains("Get-FileHash -LiteralPath $Path -Algorithm SHA256", write, StringComparison.Ordinal);
        Assert.Contains("Sha256 = $hash", write, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- R3 and R4

    private sealed record Finding(string File, string Function, string Command, int Line, bool Guarded);

    private static readonly string[] MustGuard = ["Start-Apd", "Reset-ApdProfileData", "Restore-ApdProfileData"];

    private static async Task<Finding[]> Analyze(IEnumerable<string> files, string[]? mustGuard = null)
    {
        var list = string.Join(",", files.Select(f => $"'{f}'"));
        var must = mustGuard is { Length: > 0 } ? " -MustGuard " + string.Join(",", mustGuard.Select(m => $"'{m}'")) : "";
        var (exit, output) = await Ps($"& '{LabTools("Get-UnguardedCommands.ps1")}' -Path @({list}){must}");
        Assert.True(exit == 0, output);
        var json = output[output.IndexOf('[')..];
        return JsonSerializer.Deserialize<Finding[]>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
    }

    private static IEnumerable<string> ToolScripts() => Directory.EnumerateFiles(Path.Combine(Root(), "tools"), "*.ps1", SearchOption.AllDirectories);

    private static readonly Lazy<Task<Finding[]>> AllTools = new(() => Analyze(ToolScripts(), MustGuard));

    private static string Relative(string path) => Path.GetRelativePath(Root(), path).Replace('\\', '/');

    /// <summary>
    /// The scripts of tools that start a process, change the machine and are no lab script, each with the command and the reason. Each stands here by name and by command, so a new command in
    /// the same file is not covered. The installer build runs on the development computer: it builds an installer and runs the uninstaller generator that it just built.
    /// </summary>
    private static readonly (string File, string Command, string Reason)[] ReadOnlyOrBuildOnly =
    [
        ("tools/build-installer.ps1", "Start-Process", "Builds the installer on the development computer; the process is the uninstaller generator that the script just built. It starts no app of the family and reads no site."),
        ("tools/build-installer.ps1", "call", "Calls the NSIS compiler (makensis) with the installer script on the development computer. It starts no app of the family and reads no site."),
        ("tools/verify-signatures.ps1", "call", "Calls signtool verify on the files of a release on the development computer. It reads the signature of the files and changes nothing."),
        ("tools/lab-tests/Install-WsusConsole.ps1", "Start-Job", "Runs Add-WindowsCapability in a job so that the policy restore in the finally block does not wait for a servicing call; the script holds the lab guard, runs on a lab client only and waits with a time limit."),
        ("tools/lab-tests/Install-WsusConsole.ps1", "Wait-Job", "The wait with a time limit for the job above."),
        ("tools/RemoteTestHarness/RemoteTestHarness.ps1", "Wait-Job", "Waits with a time limit for the remote test of one application. The harness runs the tests on a lab client through a remote session and stops the job at the limit."),
    ];

    [Fact]
    public async Task EveryScriptOfToolsThatStartsAProcessRunsTheAppOrChangesTheMachineCallsTheGuardBeforeThatCommand()
    {
        var all = await AllTools.Value;
        Assert.True(all.Length > 20, "The scan found too few commands: " + all.Length);
        var unguarded = all.Where(f => !f.Guarded).Where(f => !ReadOnlyOrBuildOnly.Any(r => r.File == Relative(f.File) && r.Command == f.Command)).ToList();
        Assert.True(unguarded.Count == 0, string.Join(Environment.NewLine, unguarded.Select(f => $"{Relative(f.File)}:{f.Line} {f.Command} in '{f.Function}' has no guard before it")));
        // The list of the exceptions stays true: each entry still has the command that it names.
        foreach (var (file, command, _) in ReadOnlyOrBuildOnly)
            Assert.Contains(all, f => Relative(f.File) == file && f.Command == command && !f.Guarded);
    }

    [Fact]
    public async Task TheFunctionsThatStartTheAppOrChangeTheProfileHoldTheGuardEachInItsOwnBody()
    {
        var all = await AllTools.Value;
        foreach (var name in MustGuard)
        {
            var found = all.Where(f => f.Function == name && f.Command == "(function)").ToList();
            Assert.Single(found);
            Assert.True(found[0].Guarded, $"{name} holds no guard call of its own.");
        }
        // Start-Apd starts the app: its Start-Process is a command that the scan saw and found guarded.
        Assert.Contains(all, f => Relative(f.File) == "tools/guide-capture/ApdUiDriver.ps1" && f.Function == "Start-Apd" && f.Command == "Start-Process" && f.Guarded);
    }

    [Theory]
    [InlineData("tools/guide-capture/ApdUiDriver.ps1", "    # The app starts on a lab machine only.\n    Assert-LabMachine\n", "Start-Apd", "Start-Process")]
    [InlineData("tools/guide-capture/ApdUiDriver.ps1", "    # The app starts on a lab machine only.\n    Assert-LabMachine\n", "Start-Apd", "(function)")]
    [InlineData("tools/guide-capture/ApdUiDriver.ps1", "    if (-not (Test-ApdProfileData)) { return }\n    Assert-LabMachine\n    $base = Get-ApdProfileBase\n    foreach ($name in $script:ProfileFolders) {\n        $folder = Join-Path $base $name\n        $save = $folder + '.guide-save'\n        $mark = $folder + '.guide-none'\n        if (-not (Test-Path -LiteralPath $save) -and -not (Test-Path -LiteralPath $mark)) {", "Reset-ApdProfileData", "(function)")]
    [InlineData("tools/lab-tests/Install-WsusConsole.ps1", "Assert-LabMachine\n", "", "Add-WindowsCapability")]
    [InlineData("tools/guide-capture/Capture-UpdateAndCli.ps1", "Assert-LabMachine\n", "", "Start-Process")]
    [InlineData("tools/guide-capture/Probe-ReleaseE2E.ps1", "Assert-LabMachine\n", "", "Start-Process")]
    public async Task TheGuardTestFailsWhenTheGuardIsTakenOutOfTheScript(string script, string guardText, string function, string command)
    {
        var text = Read(script).ReplaceLineEndings("\n");
        // The guard text of the script is removed (all of the calls that the text holds), and the changed copy is read as a syntax tree.
        var folder = Directory.CreateTempSubdirectory("apd-ast-").FullName;
        try
        {
            string mutated;
            if (guardText.Contains("$base = Get-ApdProfileBase", StringComparison.Ordinal))
            {
                Assert.Contains(guardText, text, StringComparison.Ordinal);
                mutated = text.Replace(guardText, guardText.Replace("    Assert-LabMachine\n", ""), StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains(guardText, text, StringComparison.Ordinal);
                mutated = text.Replace(guardText, "", StringComparison.Ordinal);
                // A guard that stands in the function Open-App or elsewhere in the file would hide the removal: the check is on the command that the name gives.
                if (script.EndsWith("Probe-ReleaseE2E.ps1", StringComparison.Ordinal)) mutated = mutated.Replace("    Assert-LabMachine\n", "", StringComparison.Ordinal);
            }
            Assert.NotEqual(text, mutated);
            var copy = Path.Combine(folder, Path.GetFileName(script));
            File.WriteAllText(copy, mutated);
            var findings = await Analyze([copy], MustGuard);
            Assert.Contains(findings, f => !f.Guarded && f.Command == command && (function == "" || f.Function == function));
            // The file as it stands has no such finding: the test fails because of the removal and for no other reason.
            var original = await Analyze([Path.Combine(Root(), script.Replace('/', Path.DirectorySeparatorChar))], MustGuard);
            Assert.DoesNotContain(original, f => !f.Guarded && f.Command == command && (function == "" || f.Function == function));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task AGuardThatMayNotRunOrComesAfterTheCommandIsNoGuard()
    {
        var folder = Directory.CreateTempSubdirectory("apd-ast-").FullName;
        try
        {
            var cases = new Dictionary<string, (string Text, bool Guarded)>
            {
                ["a-before.ps1"] = ("function F { Assert-LabMachine; Start-Process x }", true),
                ["b-after.ps1"] = ("function F { Start-Process x; Assert-LabMachine }", false),
                ["c-in-if.ps1"] = ("function F { if ($env:X) { Assert-LabMachine }; Start-Process x }", false),
                ["d-same-if.ps1"] = ("if ($env:X) { Assert-LabMachine; Start-Process x }", true),
                ["e-in-foreach.ps1"] = ("function F { foreach ($a in 1) { Assert-LabTarget $a }; New-PSSession -ComputerName x }", false),
                ["f-try-catch.ps1"] = ("function F { try { Assert-LabMachine } catch { }; Start-Process x }", false),
                ["g-script-level-before-function.ps1"] = ("Assert-LabMachine\nfunction F { Start-Process x }", true),
                ["h-other-function.ps1"] = ("function G { Assert-LabMachine }\nfunction F { Start-Process x }", false),
                ["i-none.ps1"] = ("Start-Process x", false),
                ["j-hklm.ps1"] = ("Set-ItemProperty -Path 'HKLM:\\SOFTWARE\\X' -Name a -Value 1", false),
                ["k-test-host.ps1"] = ("& $DotNet test x.dll", false),
                ["l-build-is-no-test.ps1"] = ("& $DotNet build x.csproj", true),
            };
            var files = new List<string>();
            foreach (var (name, (text, _)) in cases) { var p = Path.Combine(folder, name); File.WriteAllText(p, text); files.Add(p); }
            var findings = await Analyze(files);
            foreach (var (name, (_, guarded)) in cases)
            {
                var mine = findings.Where(f => Path.GetFileName(f.File) == name).ToList();
                if (name == "l-build-is-no-test.ps1") { Assert.Empty(mine); continue; }
                Assert.True(mine.Count > 0, name + ": no risky command was seen");
                Assert.True(mine.All(f => f.Guarded == guarded), $"{name}: expected guarded={guarded}, got {string.Join(",", mine.Select(f => f.Guarded))}");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    public static TheoryData<string> LabScripts => new()
    {
        "tools/lab-tests/Run-InSession.ps1", "tools/lab-tests/Initialize-WsusClient.ps1", "tools/lab-tests/Run-LabSuite.ps1", "tools/lab-tests/Install-WsusConsole.ps1",
        "tools/guide-capture/lab-seed/SeedCommon.ps1", "tools/MockProof/Run-MockProof.ps1", "tools/RemoteTestHarness/RemoteTestHarness.ps1", "tools/guide-capture/ApdUiDriver.ps1",
        "tools/guide-capture/Capture-UpdateAndCli.ps1", "tools/guide-capture/Probe-ReleaseE2E.ps1", "tools/guide-capture/Capture-PackagesPage.ps1", "tools/guide-capture/Capture-PackagesSupersedence.ps1",
        "tools/guide-capture/Probe-SupersedenceRule.ps1",
    };

    [Theory]
    [MemberData(nameof(LabScripts))]
    public async Task EachLabScriptHasRiskyCommandsThatTheScanSawAndThatAreAllGuarded(string script)
    {
        var all = await AllTools.Value;
        // A job or a prompt is never guarded (the analyzer lists it in every case); the exempt list of the scan test names each of them by file, and the scripts of the list below hold the rest of the commands to the guard.
        var notGuardable = new[] { "(function)", "Start-Job", "Wait-Job", "Get-Credential", "Read-Host", "prompt" };
        var mine = all.Where(f => Relative(f.File) == script && !notGuardable.Contains(f.Command)).ToList();
        Assert.True(mine.Count > 0, $"{script}: the scan saw no command that needs the guard, so the entry of this list is wrong or the scan is blind.");
        Assert.True(mine.All(f => f.Guarded), $"{script}: " + string.Join(", ", mine.Where(f => !f.Guarded).Select(f => $"{f.Command}@{f.Line}")));
        Assert.Contains("LabGuard.ps1", Read(script) + (script.EndsWith("ApdUiDriver.ps1", StringComparison.Ordinal) ? "" : Read("tools/guide-capture/ApdUiDriver.ps1")), StringComparison.Ordinal);
    }

    [Fact]
    public void TheWsusClientScriptCopiesTheGuardBesideTheScriptThatTheTaskRuns()
    {
        var text = Read("tools/lab-tests/Initialize-WsusClient.ps1");
        Assert.Contains("(Join-Path $PSScriptRoot 'LabGuard.ps1')", text, StringComparison.Ordinal);
        Assert.Contains(". (Join-Path $PSScriptRoot 'LabGuard.ps1')", Read("tools/lab-tests/Install-WsusConsole.ps1"), StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- R5

    private static string Json(string share) => JsonSerializer.Serialize(share);

    [Theory]
    [InlineData(@"\\fileserver\ContentShare$", true)]
    [InlineData(@"\\fileserver\sccm$", true)]
    [InlineData(@"\\fs01.contoso.com\ContentShare$", false)]
    [InlineData(@"\\fileserver\ContentShare", false)]
    public void TheMergeOfASiteTreatsTheTwoShareExamplesAsNoChoiceOfTheUserAndARealShareAsAChoice(string share, bool isDefault)
    {
        // The entry points of the merge rules: a share example is a default that never wins over a share that the user chose, and a real share is a choice.
        var value = JsonValue.Create(share);
        Assert.Equal(isDefault, SiteMergeRules.IsDefault("FileShareRoot", value));
        Assert.Equal(isDefault, SiteMergeRules.IsReplaceable("FileShareRoot", value));
    }

    [Fact]
    public void EachShareExampleStandsInOneConstantAndEveryUserOfItReadsThatConstant()
    {
        Assert.Equal(ShareExamples.Current, AppSettings.ExampleShare);
        Assert.Equal(ShareExamples.Earlier, AppSettings.EarlierExampleShare);
        Assert.Equal(@"\\fileserver\ContentShare$", ShareExamples.Current);
        Assert.Equal(@"\\fileserver\sccm$", ShareExamples.Earlier);
        Assert.Equal(ApplicationPackagerUI.ViewModels.Pages.SetupChecklistRules.PlaceholderShare, ShareExamples.Current);
        Assert.Equal(ShareExamples.Current, new AppSettings().FileShareRoot);
    }

    /// <summary>
    /// The lines of the source that may hold the text of a share example, each by the relative path of the file and by the whole line: the two constants, and the placeholder of the box of the share in
    /// the Settings page and in the Setup window. Another line of the same file is no exception, and a file of the same name in another folder is none.
    /// </summary>
    private static readonly (string Path, string Line)[] ShareExampleLines =
    [
        ("src/ApplicationPackagerEngine/Services/ShareExamples.cs", @"public const string Current = @""\\fileserver\ContentShare$"";"),
        ("src/ApplicationPackagerEngine/Services/ShareExamples.cs", @"public const string Earlier = @""\\fileserver\sccm$"";"),
        ("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml", @"PlaceholderText=""\\fileserver\ContentShare$"""),
        ("src/ApplicationPackagerUI/Views/Windows/SetupWindow.xaml", @"PlaceholderText=""\\fileserver\ContentShare$"" Margin=""0,0,0,12"""),
    ];

    [Fact]
    public void TheTextOfAShareExampleStandsOnlyOnTheLinesOfTheConstantsAndThePlaceholders()
    {
        var bad = new List<string>();
        foreach (var file in ProgramTexts.SourceFiles(Root(), ".cs", ".xaml", ".json", ".ps1", ".cmpivot"))
        {
            var relative = Relative(file);
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"\\\\fileserver\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                if (!ShareExampleLines.Any(a => a.Path == relative && lines[i].Trim() == a.Line)) bad.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        // The entries of the list are still there (a stale entry would let a changed line pass).
        foreach (var (path, line) in ShareExampleLines)
            Assert.Contains(File.ReadAllLines(Path.Combine(Root(), path.Replace('/', Path.DirectorySeparatorChar))), l => l.Trim() == line);
    }

    // ----------------------------------------------------------------------------------------------------------------- R6

    [Theory]
    [InlineData("Check the row")]
    [InlineData("Check the box")]
    [InlineData("Check the application")]
    [InlineData("Check each application")]
    [InlineData("Check it to publish.")]
    [InlineData("Checks every row.")]
    [InlineData("Check this application")]
    public void TheRuleRefusesTheVerbCheckOnACheckBoxAlsoWithAnArticleAndAnObject(string text)
    {
        foreach (var body in new[] { $"<CheckBox Content=\"{text}\" />", $"<CheckBox ToolTip=\"{text}\" />", $"<CheckBox AutomationProperties.Name=\"{text}\" />" })
            Assert.NotEmpty(TooltipScanner.CheckBoxColumnProblems("a.xaml", XDocument.Parse($"<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">{body}</Grid>", LoadOptions.SetLineInfo)));
        Assert.NotEmpty(TooltipScanner.CheckBoxCodeProblems("a.cs", "class A { void M() { var box = new CheckBox { Content = \"" + text + "\" }; } }"));
    }

    [Theory]
    [InlineData("Check for Updates")]
    [InlineData("Check Latest")]
    [InlineData("Checks the site on every start.")]
    [InlineData("Checks the share before it publishes.")]
    [InlineData("Checks the connection.")]
    [InlineData("Check the certificate")]
    public void TheRuleKeepsTheValidationPhrasesThatNameAClosedListOfObjects(string text) =>
        Assert.Empty(TooltipScanner.CheckBoxColumnProblems("a.xaml", XDocument.Parse($"<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><CheckBox Content=\"{text}\" /></Grid>", LoadOptions.SetLineInfo)));

    [Fact]
    public void TheValidationWordsAndObjectsAreNamedListsAndTheArticleAloneIsNoValidation()
    {
        Assert.Equal(["for", "latest"], TooltipScanner.CheckValidationWords);
        Assert.DoesNotContain("the", TooltipScanner.CheckValidationWords);
        Assert.DoesNotContain("row", TooltipScanner.CheckValidationObjects);
        Assert.DoesNotContain("box", TooltipScanner.CheckValidationObjects);
        Assert.DoesNotContain("application", TooltipScanner.CheckValidationObjects);
    }

    /// <summary>Texts that name a check box with the verb check or tick, or name its state with checked: all forms of the family.</summary>
    public static TheoryData<string> CheckBoxFormTexts => new()
    {
        "Check the row to include it", "Check each application you want", "Check all rows", "Check it to publish", "Check an app", "Tick it", "Tick them to publish", "The row is checked",
        "Apps that are checked are published", "Leave it checked", "Check this box", "Check every row", "Uncheck the box", "Unchecked rows are skipped", "A checked row has a tint",
        "Enabled apps are checked in the App Packager grid", "Rows that stay checked are published", "Applications that are not checked are left out", "Tick the box", "Ticked rows", "Check the check box",
    };

    public static TheoryData<string> NotCheckBoxTexts => new()
    {
        "Check the site", "Check the share", "Check for Updates", "Check Latest", "The signature could not be checked.", "Not checked", "2 of 2 checked.", "Check that application control allows Windows PowerShell",
        "Check the app in Intune.", "Only the selected objects are checked again on the site and planned.", "The block is checked after the settings are resolved", "Every destination of the target is checked before anything stages",
        "Source NVD, checked 2026-12-07T04:54:12Z", "I checked the list of objects above and the impact lines.", "Select the check box of the application.", "Clear the check box of each row.", "Check CVEs", "Check ConfigMgr",
        "Systems by Last Logged On User", "$CallStart.Ticks - 1", "Checks the WQL query on the site without changing anything.",
    };

    [Theory]
    [MemberData(nameof(CheckBoxFormTexts))]
    public void TheProgramTextRuleFindsEveryFormOfTheVerbCheckOrTickForACheckBox(string text) =>
        Assert.Matches(TooltipReview10Tests.CheckBoxForms, text);

    [Theory]
    [MemberData(nameof(NotCheckBoxTexts))]
    public void TheProgramTextRuleLeavesAValidationAndAStatusAlone(string text) =>
        Assert.DoesNotMatch(TooltipReview10Tests.CheckBoxForms, text);

    [Fact]
    public void NoProseOfTheDocsNamesACheckBoxWithTheVerbCheckOrTick()
    {
        var bad = new List<string>();
        var files = Directory.EnumerateFiles(Path.Combine(Root(), "docs"), "*.md", SearchOption.AllDirectories).Append(Path.Combine(Root(), "README.md"));
        foreach (var file in files)
        {
            var text = Regex.Replace(File.ReadAllText(file), "```.*?```", " ", RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                if (TooltipReview10Tests.CheckBoxForms.IsMatch(lines[i])) bad.Add($"{Path.GetRelativePath(Root(), file)}:{i + 1}: {lines[i].Trim()[..Math.Min(140, lines[i].Trim().Length)]}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    // ----------------------------------------------------------------------------------------------------------------- R7

    [Fact]
    public void TheCaptureOfTheCommandLineHelpReadsTheBufferOfTheConsoleWindowAndCutsTheVisibleFrame()
    {
        var script = Read("tools/guide-capture/Capture-UpdateAndCli.ps1");
        // The text for the record is what the window holds: its buffer, read by the console itself, and its title; no second run of the command.
        Assert.Contains("GetBufferContents", script, StringComparison.Ordinal);
        Assert.Contains("$raw.WindowTitle", script, StringComparison.Ordinal);
        Assert.Contains("Get-Content -LiteralPath $bufferFile", script, StringComparison.Ordinal);
        Assert.DoesNotContain("& $cli --help 2>&1", script, StringComparison.Ordinal);
        Assert.DoesNotContain("(Get-Location).Path + '>')", script.Replace("Write-Host ('PS ' + (Get-Location).Path + '> ') -NoNewline", ""), StringComparison.Ordinal);
        // The prompt is written by the window itself before the buffer is read, and the window is not left through -NoExit (it would draw a second prompt after the read).
        Assert.DoesNotContain("-NoExit", script, StringComparison.Ordinal);
        Assert.True(script.IndexOf("Write-Host ('PS '", StringComparison.Ordinal) < script.IndexOf("GetBufferContents", StringComparison.Ordinal));
        // The rectangle of the image is the visible frame (DWMWA_EXTENDED_FRAME_BOUNDS = 9), not the window rectangle with its invisible border of 7 pixels.
        Assert.Contains("DwmGetWindowAttribute", script, StringComparison.Ordinal);
        Assert.Contains("DwmGetWindowAttribute($h, 9,", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheScriptOfTheConsoleWindowParsesInWindowsPowerShell51()
    {
        // The window runs the script in Windows PowerShell 5.1, whose parser differs from the one of PowerShell 7 (a parse error there closes the window and the capture waits for nothing).
        var text = Read("tools/guide-capture/Capture-UpdateAndCli.ps1");
        var inner = Regex.Match(text, @"-Value @'\r?\n(?<s>.*?)\r?\n'@", RegexOptions.Singleline).Groups["s"].Value;
        Assert.Contains("GetBufferContents", inner, StringComparison.Ordinal);
        var folder = Directory.CreateTempSubdirectory("apd-parse-").FullName;
        try
        {
            var file = Path.Combine(folder, "inner.ps1");
            File.WriteAllText(file, inner);
            var (exit, output) = await Ps($"$e = $null; $t = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('{file}', [ref]$t, [ref]$e); 'ERRORS ' + $e.Count; $e | ForEach-Object {{ $_.Message }}");
            Assert.True(exit == 0 && output.Contains("ERRORS 0", StringComparison.Ordinal), output);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheImageOfTheCommandLineHelpHasNoStripOfAnotherWindowAtItsEdges()
    {
        using var image = new System.Drawing.Bitmap(Path.Combine(Root(), "docs", "images", "core-cli-help.png"));
        // The frame of a console window is a thin grey line; the console itself is near black. A strip of the window behind (the blue of the sliver that the review saw) has a strong colour.
        int Strong(int x)
        {
            var count = 0;
            for (var y = 0; y < image.Height; y++)
            {
                var c = image.GetPixel(x, y);
                if (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 60) count++;
            }
            return count;
        }
        // The console text starts at the left edge, so that column holds coloured text pixels; the right edge holds the scroll bar and the frame only.
        foreach (var x in new[] { image.Width - 2, image.Width - 1 })
            Assert.True(Strong(x) < 5, $"The column {x} of core-cli-help.png holds {Strong(x)} pixels of a strong colour: a strip of another window shows at the edge.");
        var bottom = 0;
        for (var x = 0; x < image.Width; x++)
        {
            var c = image.GetPixel(x, image.Height - 1);
            if (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 60) bottom++;
        }
        Assert.True(bottom < 5, $"The last row of core-cli-help.png holds {bottom} pixels of a strong colour.");
    }

    // ----------------------------------------------------------------------------------------------------------------- R8

    private static Regex NonBuilderName()
    {
        var pattern = Regex.Match(Read("tools/guide-capture/IdentifierScan.ps1"), @"\$script:NonBuilderNamePattern = '(?<p>[^']+)'").Groups["p"].Value;
        Assert.NotEmpty(pattern);
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [Theory]
    [InlineData("CLIENT02", true)]
    [InlineData("client02.contoso.com", true)]
    [InlineData("wsus01.contoso.com", true)]
    [InlineData("WSUS01", true)]
    [InlineData("CM02", true)]
    [InlineData("DC02", true)]
    [InlineData("CLIENT011", true)]
    [InlineData("{E9FAF0E5-DC93-494E-848C-4BF89FEE18DA}", false)]
    [InlineData("{E9FAF0E5-1234-DC93-848C-4BF89FEE18DA}", false)]
    [InlineData("CLIENT02-VM", true)]
    [InlineData("\\cm0", false)]
    [InlineData("CLIENT01", false)]
    [InlineData("cm01.contoso.com", false)]
    [InlineData("DC01", false)]
    [InlineData("192.168.50.10 MCM CM01 contoso.com", false)]
    public void TheIdentifierPatternNamesAMachineThatTheBuilderDoesNotShipAndLeavesTheBuilderDefaults(string text, bool found) =>
        Assert.Equal(found, NonBuilderName().IsMatch(text));

    [Theory]
    [InlineData("CLIENT02", "NonBuilderName")]
    [InlineData("the host wsus01.contoso.com", "NonBuilderName")]
    [InlineData("CLIENT01 and CM01.contoso.com", "")]
    public async Task TheScanFunctionReportsAMachineThatTheBuilderDoesNotShip(string text, string expected)
    {
        var (exit, output) = await Ps($"$env:GUIDE_OWNER_NAMES = 'zzOwnerName'; . '{Capture("IdentifierScan.ps1")}'; (Find-IdentifierKinds '{text}' (Get-IdentifierPatterns -UsersFolder)) -join ','");
        Assert.True(exit == 0, output);
        Assert.Equal(expected, output.Trim());
    }

    [Fact]
    public void NoRecordedTextOfAGuideImageNamesAMachineThatTheBuilderDoesNotShip()
    {
        var pattern = NonBuilderName();
        var bad = new List<string>();
        foreach (var entry in JsonDocument.Parse(Read("docs/images/text-manifest.json")).RootElement.EnumerateObject())
            foreach (var text in entry.Value.GetProperty("Texts").EnumerateArray().Select(t => t.GetString() ?? ""))
                if (pattern.Match(text) is { Success: true } m) bad.Add($"{entry.Name}: '{m.Value}'");
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Distinct()));
    }

    [Fact]
    public void NoPlaceholderOfTheUiNamesAMachineThatTheBuilderDoesNotShip()
    {
        var pattern = NonBuilderName();
        var bad = new List<string>();
        foreach (var piece in ProgramTexts.All(Root(), scripts: false))
            if (pattern.IsMatch(piece.Text) && Path.GetFileName(piece.Path) != "text-manifest.json") bad.AddRange(piece.Find(pattern));
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        Assert.DoesNotContain("PlaceholderText=\"wsus01", settings, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding Wsus.ServerName, UpdateSourceTrigger=PropertyChanged}\"", settings, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCaptureOfTheLiveClientViewsFiltersToTheBuilderDefaultClientAndTheWqlPreviewUsesItToo()
    {
        var hygiene = Read("tools/guide-capture/Capture-ToolsHygiene.ps1");
        Assert.Contains("'tools-site-hygiene-live-clients' = 'CLIENT01'", hygiene, StringComparison.Ordinal);
        Assert.Contains("'tools-site-hygiene-live-inactive' = 'CLIENT01'", hygiene, StringComparison.Ordinal);
        var scenarios = Read("tools/guide-capture/Capture-Scenarios.ps1");
        Assert.Contains("SMS_R_System.Name = \"CLIENT01\"", scenarios, StringComparison.Ordinal);
        Assert.Contains("Set-ElText (Need-El 'txtWql') $PreviewQuery", scenarios, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- R9

    [Fact]
    public async Task TheInputsOfTheBuildHoldTheWorkflowFilesAndTheRootFilesThatTwoTestsRead()
    {
        var folder = Directory.CreateTempSubdirectory("apd-inputs-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "src"));
            Directory.CreateDirectory(Path.Combine(folder, ".github", "workflows"));
            Directory.CreateDirectory(Path.Combine(folder, ".git"));
            Directory.CreateDirectory(Path.Combine(folder, "installer"));
            File.WriteAllText(Path.Combine(folder, "installer", "App.nsi"), "x");
            File.WriteAllText(Path.Combine(folder, "src", "a.cs"), "a");
            File.WriteAllText(Path.Combine(folder, ".github", "workflows", "ci.yml"), "on: push");
            File.WriteAllText(Path.Combine(folder, ".editorconfig"), "root = true");
            File.WriteAllText(Path.Combine(folder, ".gitignore"), "bin/");
            File.WriteAllText(Path.Combine(folder, ".git", "config"), "x");
            var (exit, output) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $m = New-BuildManifest '{folder}'; ($m.Inputs.Keys | Sort-Object) -join ','");
            Assert.True(exit == 0, output);
            var keys = output.Trim().Split(',');
            Assert.Contains(".github/workflows/ci.yml", keys);
            Assert.Contains("installer/App.nsi", keys);
            Assert.Contains(".editorconfig", keys);
            Assert.Contains(".gitignore", keys);
            Assert.Contains("src/a.cs", keys);
            Assert.DoesNotContain(keys, k => k.StartsWith(".git/", StringComparison.Ordinal));

            // A changed workflow file stops the run like a changed source file.
            var (exit2, output2) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $before = New-BuildManifest '{folder}'; Set-Content -LiteralPath '{Path.Combine(folder, ".github", "workflows", "ci.yml")}' -Value 'on: pull_request'; "
                + "$after = New-BuildManifest '" + folder + "'; (Compare-HashTables $before.Inputs $after.Inputs) -join ','");
            Assert.True(exit2 == 0 && output2.Contains(".github/workflows/ci.yml (changed)", StringComparison.Ordinal), output2);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void ATestThatReadsTheGitHistoryIsSkippedWithAReasonWhereThereIsNoHistory()
    {
        var folder = Directory.CreateTempSubdirectory("apd-git-").FullName;
        try
        {
            Assert.Equal(RequiresGitHistoryFactAttribute.Reason, RequiresGitHistoryFactAttribute.SkipReason(folder));
            Assert.Contains("no history", RequiresGitHistoryFactAttribute.Reason, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.Combine(folder, ".git"));
            Assert.Null(RequiresGitHistoryFactAttribute.SkipReason(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
        var method = typeof(GuideImages.GuideImageStalenessTests).GetMethod("TheStaleImagesOfTheRepositoryAreReported")!;
        Assert.Single(method.GetCustomAttributes(typeof(RequiresGitHistoryFactAttribute), false));
        Assert.Empty(method.GetCustomAttributes(typeof(FactAttribute), false).Where(a => a.GetType() == typeof(FactAttribute)));
    }

    [Fact]
    public void ATestOfTheStaleImageScriptIsSkippedWithTheReasonOfTheMissingProgramWhereGitOrPwshIsMissing()
    {
        var folder = Directory.CreateTempSubdirectory("apd-pwsh-").FullName;
        try
        {
            var path = folder + Path.PathSeparator + @"C:\no\such\folder";
            Assert.Equal(GitProgram.Reason, GitProgram.SkipReasonWithPowerShell7(path));
            File.WriteAllText(Path.Combine(folder, "git.exe"), "x");
            Assert.Equal(GitProgram.PowerShell7Reason, GitProgram.SkipReasonWithPowerShell7(path));
            Assert.Null(GitProgram.SkipReason(path));
            File.WriteAllText(Path.Combine(folder, "pwsh.exe"), "x");
            Assert.Null(GitProgram.SkipReasonWithPowerShell7(path));
            Assert.Equal(GitProgram.Reason, GitProgram.SkipReasonWithPowerShell7(null));
        }
        finally { Directory.Delete(folder, recursive: true); }
        // Each of the nine tests of the stale-image script asks for pwsh as well as git.
        var fixtures = typeof(GuideImages.GuideImageStalenessTests).GetMethods()
            .Select(m => m.GetCustomAttributes(typeof(RequiresGitProgramFactAttribute), false).Cast<RequiresGitProgramFactAttribute>().SingleOrDefault()).Where(a => a is not null).ToList();
        Assert.Equal(9, fixtures.Count);
        Assert.All(fixtures, a => Assert.True(a!.NeedsPowerShell7));
    }

    [Fact]
    public void ATestThatBuildsASmallRepositoryIsSkippedWithAReasonWhereGitIsNotInstalled()
    {
        var folder = Directory.CreateTempSubdirectory("apd-git-").FullName;
        try
        {
            Assert.Equal(GitProgram.Reason, GitProgram.SkipReason(folder));
            Assert.Equal(GitProgram.Reason, GitProgram.SkipReason(""));
            Assert.Equal(GitProgram.Reason, GitProgram.SkipReason(null));
            File.WriteAllText(Path.Combine(folder, "git.exe"), "x");
            Assert.Null(GitProgram.SkipReason(folder + Path.PathSeparator + @"C:\no\such\folder"));
        }
        finally { Directory.Delete(folder, recursive: true); }
        // Each test of the fixture class that runs git carries the attribute, and no plain Fact is left there.
        var methods = typeof(GuideImages.GuideImageStalenessTests).GetMethods().Where(m => m.GetCustomAttributes(typeof(FactAttribute), false).Length > 0).ToList();
        Assert.True(methods.Count >= 10);
        Assert.All(methods, m => Assert.True(m.GetCustomAttributes(typeof(RequiresGitProgramFactAttribute), false).Length + m.GetCustomAttributes(typeof(RequiresGitHistoryFactAttribute), false).Length == 1, m.Name));
    }

    // ----------------------------------------------------------------------------------------------------------------- R10

    [Fact]
    public void EveryFailOrRefusedLineOfTheScenarioCaptureGoesThroughTheFailureFlag()
    {
        var bad = new List<string>();
        var lines = Read("tools/guide-capture/Capture-Scenarios.ps1").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith("function Write-ScenarioFailure", StringComparison.Ordinal)) continue;
            foreach (Match m in Regex.Matches(line, @"([""'])(?:FAIL|REFUSED) ", RegexOptions.CultureInvariant))
                if (!line[..m.Index].TrimEnd().EndsWith("Write-ScenarioFailure", StringComparison.Ordinal)) bad.Add($"Capture-Scenarios.ps1:{i + 1}: {line.Trim()}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public async Task ARunWithAFailureEndsWithExitCode1AndARunWithNoneEndsWith0()
    {
        var text = Read("tools/guide-capture/Capture-Scenarios.ps1").ReplaceLineEndings("\n");
        var flag = Regex.Match(text, @"(?m)^\$script:ScenarioFailed = \$false\nfunction Write-ScenarioFailure.*$");
        var end = Regex.Match(text, @"(?m)^if \(\$script:ScenarioFailed\).*$");
        Assert.True(flag.Success && end.Success, "The failure flag, its function and the exit line must stand in the script.");
        Assert.True(flag.Index < end.Index);
        Assert.Contains("exit 1", end.Value, StringComparison.Ordinal);
        var folder = Directory.CreateTempSubdirectory("apd-scn-").FullName;
        try
        {
            var failing = Path.Combine(folder, "failing.ps1");
            var passing = Path.Combine(folder, "passing.ps1");
            File.WriteAllText(failing, flag.Value + "\nWrite-ScenarioFailure 'FAIL light x.png: an identifier (Sid) is on screen'\n" + end.Value + "\n");
            File.WriteAllText(passing, flag.Value + "\n'OK light x.png'\n" + end.Value + "\n");
            var (failExit, failOut) = await Ps($"& '{failing}'; exit $LASTEXITCODE");
            Assert.Equal(1, failExit);
            Assert.Contains("FAIL light x.png", failOut, StringComparison.Ordinal);
            Assert.Contains("Do not copy the images of this run into docs", failOut, StringComparison.Ordinal);
            var (passExit, passOut) = await Ps($"& '{passing}'; exit $LASTEXITCODE");
            Assert.Equal(0, passExit);
            Assert.DoesNotContain("FAILED", passOut, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
