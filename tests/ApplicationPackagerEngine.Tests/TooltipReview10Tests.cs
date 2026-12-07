using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 10 (H1 to H9). H1 to H3: no identifier in a guide image, the text of each image recorded at the capture (UI Automation), a scan that fails closed.
/// H4: the stop of the load in the Workbench window test. H6: the check box rule. H7: removed wording in a guide image. H8: MECM, MEMCM, SCCM and MCM in program text.
/// H9: the host guard of the lab scripts. H5 is pinned in LabSuiteFreshBuildTests.
/// </summary>
public class TooltipReview10Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static XDocument Xaml(string body) => XDocument.Parse($"<Grid {Ns}>{body}</Grid>", LoadOptions.SetLineInfo);

    // ----------------------------------------------------------------------------------------------------------------- H4

    /// <summary>A class with the name of the real one: its method starts the call that fails, so the name is in the stack but not in the first frame.</summary>
    private static class WorkbenchWindowViewModel
    {
        public static void InitializeAsync() => ReadSettingsOfTheLoad();

        private static void ReadSettingsOfTheLoad()
        {
            string? none = null;
            _ = none!.Length;
        }
    }

    [Fact]
    public void ANullReferenceFromCodeThatTheLoadCallsIsNotTheStopOfTheLoad()
    {
        NullReferenceException? nested = null;
        try { WorkbenchWindowViewModel.InitializeAsync(); }
        catch (NullReferenceException e) { nested = e; }
        Assert.NotNull(nested);
        // The name of the load is in the stack, in a frame below the throw site.
        Assert.Contains("WorkbenchWindowViewModel.InitializeAsync", nested!.StackTrace, StringComparison.Ordinal);
        Assert.False(TooltipReview7WindowTests.IsTheStopOfTheLoad(nested), nested.StackTrace);
    }

    [Fact]
    public async Task OnlyTheFirstFrameOfTheLoadIsTheStop()
    {
        var viewModel = new ApplicationPackagerUI.ViewModels.Windows.WorkbenchWindowViewModel(null!, null!, null!, null!);
        var stop = await Assert.ThrowsAsync<NullReferenceException>(() => viewModel.InitializeAsync());
        Assert.True(TooltipReview7WindowTests.IsTheStopOfTheLoad(stop), stop.ToString());
    }

    // ----------------------------------------------------------------------------------------------------------------- H6

    [Theory]
    [InlineData("<CheckBox Content=\"Check all\" />", "content of a check box")]
    [InlineData("<CheckBox Content=\"Check application\" />", "content of a check box")]
    [InlineData("<CheckBox AutomationProperties.Name=\"Check row\" />", "accessible name")]
    [InlineData("<CheckBox ToolTip=\"Checks this application.\" />", "starts with 'Checks'")]
    [InlineData("<CheckBox ToolTip=\"Marks this application.\" />", "starts with 'Marks'")]
    [InlineData("<CheckBox><CheckBox.ToolTip>Checks every row.</CheckBox.ToolTip></CheckBox>", "starts with 'Checks'")]
    [InlineData("<CheckBox><CheckBox.ToolTip><TextBlock Text=\"Check the row\" /></CheckBox.ToolTip></CheckBox>", "starts with 'Check'")]
    [InlineData("<CheckBox><CheckBox.ToolTip><TextBlock Text=\"Check every row\" /></CheckBox.ToolTip></CheckBox>", "starts with 'Check'")]
    [InlineData("<CheckBox ToolTipService.ToolTip=\"Checks this application.\" />", "starts with 'Checks'")]
    [InlineData("<CheckBox><CheckBox.Content>Check all rows</CheckBox.Content></CheckBox>", "content of a check box")]
    [InlineData("<CheckBox>Check all rows</CheckBox>", "text of a check box")]
    [InlineData("<DataGridTemplateColumn><DataGridTemplateColumn.Header>Check</DataGridTemplateColumn.Header><DataGridTemplateColumn.CellTemplate><DataTemplate><CheckBox /></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn>", "header of a check box column")]
    public void TheRuleRefusesEveryFormOfTheVerbCheckOnACheckBox(string body, string reason)
    {
        var problems = TooltipScanner.CheckBoxColumnProblems("a.xaml", Xaml(body)).ToList();
        if (reason == "NONE") Assert.Empty(problems);
        else Assert.Contains(problems, p => p.Contains(reason, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<CheckBox Content=\"Check for a new version when the app starts\" />")]
    [InlineData("<CheckBox Content=\"Check latest\" />")]
    [InlineData("<CheckBox ToolTip=\"Checks for a newer release.\" />")]
    [InlineData("<CheckBox ToolTip=\"Checks the site on every start.\" />")]
    [InlineData("<CheckBox Content=\"Select all\" ToolTip=\"Selects every application.\" />")]
    [InlineData("<CheckBox Content=\"{Binding Label}\" ToolTip=\"{Binding Tip}\" />")]
    public void TheRuleKeepsTheValidationPhrasesAndTheWordSelect(string body) =>
        Assert.Empty(TooltipScanner.CheckBoxColumnProblems("a.xaml", Xaml(body)));

    [Fact]
    public void TheValidationPhrasesAreANamedList() =>
        Assert.Equal(["for", "latest"], TooltipScanner.CheckValidationWords);

    [Theory]
    [InlineData("var all = new CheckBox { Content = \"Check all\", ToolTip = \"Selects every row.\" };")]
    [InlineData("var all = new System.Windows.Controls.CheckBox { Content = new TextBlock { Text = \"Check all\" } };")]
    [InlineData("var box = new CheckBox(); box.ToolTip = \"Checks this row.\";")]
    [InlineData("var box = new CheckBox(); AutomationProperties.SetName(box, \"Check row\");")]
    [InlineData("var column = new DataGridCheckBoxColumn { Header = \"Check\" };")]
    [InlineData("var column = new DataGridCheckBoxColumn { Header = \"Mark\" };")]
    public void TheRuleRefusesTheVerbCheckOnACheckBoxThatTheCodeBuilds(string code) =>
        Assert.NotEmpty(TooltipScanner.CheckBoxCodeProblems("a.cs", "class A { void M() { " + code + " } }"));

    [Fact]
    public void TheRuleLeavesACheckBoxThatTheCodeBuildsWithSelectAlone() =>
        Assert.Empty(TooltipScanner.CheckBoxCodeProblems("a.cs", "class A { void M() { var all = new CheckBox { Content = \"All languages\", ToolTip = \"Selects every language.\" }; "
            + "var box = new CheckBox(); AutomationProperties.SetName(box, \"Select row\"); var c = new DataGridCheckBoxColumn { Header = \"Select\" }; } }"));

    [Fact]
    public void NoCheckBoxThatTheCodeOfTheUiBuildsUsesTheVerbCheckOrMark() =>
        Assert.True(!TooltipScanner.CheckBoxCodeProblems(TooltipScanner.UiRoot(), code: true).Any(), string.Join(Environment.NewLine, TooltipScanner.CheckBoxCodeProblems(TooltipScanner.UiRoot(), code: true)));

    // ----------------------------------------------------------------------------------------------------------------- H8

    /// <summary>
    /// The names of an earlier product that stay as code, each with the file and the exact text: the value of an old setting or target, a key that is kept so that an old file
    /// loads, the site code of the lab as a value, a name that the app creates (a created name never changes). A text that only contains one of these is no exception.
    /// </summary>
    private static readonly (string File, string Text)[] OldNamesThatStay =
    [
        ("CveReport.cs", "MECM"),                  // the earlier key of the CVE report source list
        ("DeploymentTargets.cs", "MECM"),          // the earlier value of a target
        ("OneClickDestinations.cs", "MECM"),       // the earlier name of a destination
        ("PowerShellOptionsImport.cs", "MECM.ServerFQDN"), // the key of an old PowerShell option
        ("PowerShellOptionsImport.cs", "MECM"),    // the earlier value of a target
        ("CollectionComplianceViewModel.cs", "SCCM Infrastructure"), // the saved name of a category of the collection templates
        ("AppSettings.cs", "MCM"),                 // the site code of the lab as the default value
        ("PackagerExecutionService.cs", "MCM"),
        ("SettingsViewModel.cs", "MCM"),
        ("SettingsPage.xaml", "MCM"),              // the example in the site code box
        ("SetupWindow.xaml", "MCM"),
    ];

    private static readonly Regex OldProductName = new(@"\b(?:MECM|MEMCM|SCCM|MCM)\b", RegexOptions.CultureInvariant);

    [Fact]
    public void NoTextOfTheProgramNamesTheProductMecmMemcmSccmOrMcm()
    {
        var bad = new List<string>();
        foreach (var piece in ProgramTexts.All(Root(), scripts: true))
        {
            if (!OldProductName.IsMatch(piece.Text)) continue;
            var file = Path.GetFileName(piece.Path);
            if (OldNamesThatStay.Any(a => a.File == file && a.Text == piece.Text.Trim())) continue;
            // The names of the collections that the app creates: SCCM | Console, SCCM | Site Servers.
            if (file == "operational-collections.json" && piece.Text.StartsWith("SCCM | ", StringComparison.Ordinal)) continue;
            bad.AddRange(piece.Find(OldProductName));
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    /// <summary>The share example is a visible default, so it holds no old product name. The earlier example stays only as a value that an old settings file can hold.</summary>
    [Fact]
    public void NoTextOfTheProgramNamesACheckBoxWithTheVerbCheckOrTick()
    {
        // The guide images showed "Enabled apps are checked in the App Packager grid" (the text of the Discover prompt). The tips have their own rule; this rule reads every other text of the program.
        var bad = ProgramTexts.All(Root(), scripts: true).SelectMany(p => p.Find(CheckBoxForms)).ToList();
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void TheShareExampleOfTheUiHoldsNoOldProductNameAndTheEarlierExampleStaysOnlyAsAValueToRecognise()
    {
        var earlier = new Regex(@"\\fileserver\\sccm\$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var bad = ProgramTexts.All(Root(), scripts: true)
            .Where(p => earlier.IsMatch(p.Text) && !(p.Path.Replace('\\', '/') =="src/ApplicationPackagerEngine/Services/ShareExamples.cs" && p.Text == ApplicationPackagerEngine.Services.ShareExamples.Earlier))
            .Select(p => Path.GetRelativePath(Root(), p.Path)).ToList();
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        Assert.Equal(@"\\fileserver\ContentShare$", AppSettings.ExampleShare);
        Assert.Equal(AppSettings.ExampleShare, new AppSettings().FileShareRoot);
        // A settings file of an earlier version, and one of today, both count as a file with no share that the user chose.
        foreach (var share in new[] { AppSettings.ExampleShare, AppSettings.EarlierExampleShare })
        {
            var s = new AppSettings { SiteCodeSaved = true, SiteCode = "P01", DownloadRoot = @"D:\ap", FileShareRoot = share, Systems = new SystemsInUse { ConfigMgr = true } };
            Assert.False(SetupChecklistRules.SettingsComplete(s), share);
        }
    }

    [Fact]
    public void TheCommandLineHelpNamesTheEarlierTargetsAsCodeOrNotAtAll()
    {
        var text = Read("src/ApplicationPackagerBuild/BuildArguments.cs");
        Assert.DoesNotContain("The earlier MECM names still work", text, StringComparison.Ordinal);
        Assert.Contains("The earlier target names still work", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoProseOfTheDocsNamesTheProductMecmMemcmSccmOrMcmOutsideCode()
    {
        var bad = new List<string>();
        var files = Directory.EnumerateFiles(Path.Combine(Root(), "docs"), "*.md", SearchOption.AllDirectories).Append(Path.Combine(Root(), "README.md"));
        foreach (var file in files)
        {
            var text = Regex.Replace(File.ReadAllText(file), "```.*?```", m => new string(' ', 0), RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var prose = Regex.Replace(lines[i], "`[^`\n]*`", " ");
                if (OldProductName.IsMatch(prose)) bad.Add($"{Path.GetRelativePath(Root(), file)}:{i + 1}: {prose.Trim()}");
            }
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void TheRuleKnowsTheOldNamesAndTheNamesThatStay()
    {
        Assert.Matches(OldProductName, "Connected to MECM");
        Assert.Matches(OldProductName, "the SCCM console");
        Assert.DoesNotMatch(OldProductName, "MECMAndIntune");
        Assert.DoesNotMatch(OldProductName, "Mecm");
    }

    // ----------------------------------------------------------------------------------------------------------------- H9

    private static string LabTools(string name) => Path.Combine(Root(), "tools", "lab-tests", name);

    // The guard file loads first and with the error action Stop: a missing or broken guard ends the run before the body. A call of a function that does not exist must not look like a refusal or like an allow.
    private static async Task<(int Exit, string Output)> Guard(string body) =>
        await LabSuiteFreshBuildTests.Powershell($"$ErrorActionPreference = 'Stop'; . '{LabTools("LabGuard.ps1")}'; {body}");

    [Theory]
    [InlineData("DEVBOX01")]
    [InlineData("devbox01")]
    [InlineData("DEVBOX01.contoso.com")]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData(".")]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    [InlineData("")]
    [InlineData("DC01")]
    [InlineData("SOMEOTHER")]
    [InlineData("CM011")]
    public async Task TheGuardRefusesEveryTargetThatIsThisComputerOrNotALabMachine(string target)
    {
        var (exit, output) = await Guard($"try {{ Assert-LabTarget '{target}' 'DEVBOX01'; 'ALLOWED' }} catch {{ 'REFUSED: ' + $_.Exception.Message; exit 3 }}");
        Assert.Equal(3, exit);
        // The refusal must be the guard's own text. A missing guard file also ends in a catch, and that must not pass as a refusal.
        Assert.Contains("REFUSED: The target '" + target + "' is ", output, StringComparison.Ordinal);
        Assert.True(output.Contains("is this computer", StringComparison.Ordinal) || output.Contains("is not a lab machine", StringComparison.Ordinal), output);
    }

    [Theory]
    [InlineData("CLIENT01")]
    [InlineData("client01")]
    [InlineData("CM01")]
    [InlineData("cm01.contoso.com")]
    public async Task TheGuardAllowsTheLabMachinesFromAnotherComputer(string target)
    {
        var (exit, output) = await Guard($"Assert-LabTarget '{target}' 'DEVBOX01'; 'ALLOWED'");
        Assert.True(exit == 0 && output.Contains("ALLOWED", StringComparison.Ordinal), output);
    }

    [Theory]
    [InlineData("CLIENT01", "CLIENT01")]
    [InlineData("CM01", "CM01")]
    [InlineData("cm01.contoso.com", "CM01")]
    public async Task TheGuardRefusesALabMachineThatIsThisComputer(string target, string local)
    {
        var (exit, output) = await Guard($"try {{ Assert-LabTarget '{target}' '{local}'; 'ALLOWED' }} catch {{ $_.Exception.Message; exit 3 }}");
        Assert.Equal(3, exit);
        Assert.Contains("is this computer. A lab script works on CLIENT01 or CM01 only.", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DEVBOX01", 3)]
    [InlineData("OTHER", 3)]
    [InlineData("CLIENT01", 0)]
    [InlineData("cm01", 0)]
    public async Task ARunOfTestsOrTheAppOnTheComputerWhereItRunsIsAllowedOnALabMachineOnly(string computer, int expected)
    {
        var (exit, output) = await Guard($"try {{ Assert-LabMachine '{computer}'; 'OK' }} catch {{ $_.Exception.Message; exit 3 }}");
        Assert.Equal(expected, exit);
        if (expected == 0) Assert.Contains("OK", output, StringComparison.Ordinal);
        else Assert.Contains("This computer is not a lab machine", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCredentialComesFromTheLabFileOnlyAndNeverFromAPrompt()
    {
        var folder = Directory.CreateTempSubdirectory("apd-guard-").FullName;
        try
        {
            var good = Path.Combine(folder, "lab.ps1");
            var notACredential = Path.Combine(folder, "none.ps1");
            File.WriteAllText(good, "$LabCredential = New-Object System.Management.Automation.PSCredential('contoso\\labadmin', (ConvertTo-SecureString 'not-a-secret' -AsPlainText -Force))");
            File.WriteAllText(notACredential, "$LabCredential = 'text'");
            string Run(string file, string path) => $"$script:LabCredentialFile = '{file}'; try {{ $c = Get-LabCredential '{path}'; 'GOT ' + $c.UserName }} catch {{ 'THROWN: ' + $_.Exception.Message; exit 3 }}";
            // The file is the lab file: the credential comes back.
            var (okExit, ok) = await Guard(Run(good, good));
            Assert.True(okExit == 0 && ok.Contains("GOT contoso\\labadmin", StringComparison.Ordinal), ok);
            // Another path than the lab file: refused.
            var (otherExit, other) = await Guard(Run(good, notACredential));
            Assert.Equal(3, otherExit);
            Assert.Contains("only", other, StringComparison.Ordinal);
            // The lab file is missing: thrown, no prompt (the run has no console to prompt in; a prompt would not return 3).
            var (missingExit, missing) = await Guard(Run(Path.Combine(folder, "absent.ps1"), Path.Combine(folder, "absent.ps1")));
            Assert.Equal(3, missingExit);
            Assert.Contains("missing", missing, StringComparison.Ordinal);
            // The lab file defines no credential.
            var (badExit, bad) = await Guard(Run(notACredential, notACredential));
            Assert.Equal(3, badExit);
            Assert.Contains("does not define a credential", bad, StringComparison.Ordinal);
            // The default path is the lab file of the vault.
            var (pathExit, path) = await Guard("$script:LabCredentialFile");
            Assert.True(pathExit == 0 && path.Contains("lab-credentials.local.ps1", StringComparison.Ordinal), path);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The lab scripts: each one that opens a remote session, runs tests or starts the app, with the guard call that must come before its first use.</summary>
    public static TheoryData<string, string, string> LabScripts => new()
    {
        { "tools/lab-tests/Run-InSession.ps1", "Assert-LabTarget $Target", "New-PSSession" },
        { "tools/lab-tests/Initialize-WsusClient.ps1", "Assert-LabTarget $Target", "New-PSSession" },
        { "tools/lab-tests/Run-LabSuite.ps1", "Assert-LabMachine", "vstest" },
        { "tools/guide-capture/lab-seed/SeedCommon.ps1", "Assert-LabTarget $Target", "New-PSSession" },
        { "tools/MockProof/Run-MockProof.ps1", "Assert-LabTarget $Target", "Invoke-Command" },
        { "tools/RemoteTestHarness/RemoteTestHarness.ps1", "Assert-LabTarget $ComputerName", "Invoke-Command" },
        { "tools/guide-capture/ApdUiDriver.ps1", "Assert-LabMachine", "Start-Process -FilePath $Exe" },
    };

    [Theory]
    [MemberData(nameof(LabScripts))]
    public void EachLabScriptCallsTheGuardBeforeItOpensASessionRunsTestsOrStartsTheApp(string script, string guard, string use)
    {
        var text = Read(script);
        Assert.Contains("LabGuard.ps1", text, StringComparison.Ordinal);
        var guardAt = text.IndexOf(guard, StringComparison.Ordinal);
        Assert.True(guardAt > 0, $"{script} does not call {guard}.");
        var useAt = text.IndexOf(use, guardAt > 0 ? 0 : 0, StringComparison.Ordinal);
        // The first use of the call that needs the guard (outside a comment line) comes after the guard.
        var firstUse = text.Split('\n').Select((line, i) => (line, i)).First(x => x.line.Contains(use, StringComparison.Ordinal) && !x.line.TrimStart().StartsWith('#') && !x.line.TrimStart().StartsWith("<#", StringComparison.Ordinal) && !x.line.TrimStart().StartsWith("The ", StringComparison.Ordinal));
        var guardLine = text[..guardAt].Count(c => c == '\n');
        Assert.True(guardLine < firstUse.i, $"{script}: the guard (line {guardLine + 1}) must come before the first use of {use} (line {firstUse.i + 1}).");
        Assert.True(useAt >= 0);
    }

    [Fact]
    public void TheHarnessDefaultsToTheLabFileAndAsksForNothing()
    {
        var text = Read("tools/RemoteTestHarness/RemoteTestHarness.ps1");
        Assert.DoesNotMatch(@"\[Parameter\(Mandatory\)\]\s*\[string\]\$ComputerName", text);
        Assert.DoesNotMatch(@"\[Parameter\(Mandatory\)\]\s*\[PSCredential\]\$Credential", text);
        Assert.Contains("[string]$ComputerName = 'CLIENT01'", text, StringComparison.Ordinal);
        Assert.Contains("Get-LabCredential", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoLabScriptAsksForACredential()
    {
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "tools"), "*.ps1", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimStart();
                if (line.StartsWith('#')) continue;
                if (Regex.IsMatch(line, @"\b(?:Get-Credential|Read-Host|PromptForCredential|PromptForChoice)\b|-AsSecureString\b"))
                    bad.Add($"{Path.GetRelativePath(Root(), file)}:{i + 1}: {line}");
            }
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void ARemoteTargetThatTheGuardNeverSawIsRefusedByEachScriptThatTakesOne()
    {
        // Every script that takes a -Target or -ComputerName and opens a remote session names the guard, so a new script cannot skip it.
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "tools"), "*.ps1", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            if (name is "LabGuard.ps1") continue;
            var opens = Regex.IsMatch(text, @"(?m)^[^#\r\n]*\b(?:New-PSSession|Invoke-Command)\b[^\r\n]*-ComputerName\b|(?m)^[^#\r\n]*\bNew-PSSession\b[^\r\n]*-ComputerName\b");
            if (opens && !text.Contains("Assert-LabTarget", StringComparison.Ordinal)) bad.Add(Path.GetRelativePath(Root(), file));
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    // ----------------------------------------------------------------------------------------------------------------- H2

    private static string Capture(string name) => Path.Combine(Root(), "tools", "guide-capture", name);

    private static async Task<(int Exit, string Output)> Scan(string body, params (string Name, string Value)[] environment)
    {
        var set = string.Concat(environment.Select(e => $"$env:{e.Name} = '{e.Value}'; "));
        return await LabSuiteFreshBuildTests.Powershell($"{set}. '{Capture("IdentifierScan.ps1")}'; {body}");
    }

    [Theory]
    [InlineData("In use: C:\\Users\\S-1-5-21-1111111111-2222222222-3333333333-1106\\SiteHygiene\\site-hygiene-audit.jsonl", "Sid")]
    [InlineData("AuditLog: Pass. The log can be written: D:\\x\\Users\\S-1-5-21-1-2-3-4\\a.jsonl", "Sid")]
    [InlineData("a name that matters: Zeta-Object-9", "Deny")]
    [InlineData("the profile of zzOwnerName here", "Owner")]
    [InlineData("the computer ZZOWNERNAME.contoso.com", "Owner")]
    public async Task TheScanFindsASidADeniedNameAndAnOwnerNameInAScreenText(string text, string kind)
    {
        var (exit, output) = await Scan($"(Find-IdentifierKinds '{text}') -join ','", ("GUIDE_DENY_NAMES", "Zeta-Object-\\d"), ("GUIDE_OWNER_NAMES", "zzOwnerName"));
        Assert.True(exit == 0, output);
        Assert.Contains(kind, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Jason Ulbright", "")]
    [InlineData("signed by CN=Jason Ulbright and the profile jason", "Owner")]
    [InlineData("the profile jason here", "Owner")]
    public async Task ThePublisherNameOfTheProductIsNoFindingButTheProfileNameIs(string text, string expected)
    {
        var (exit, output) = await Scan($"(Find-IdentifierKinds '{text}') -join ','", ("GUIDE_OWNER_NAMES", "jason"));
        Assert.True(exit == 0, output);
        Assert.Equal(expected, output.Trim());
    }

    [Theory]
    [InlineData("CM01 contoso.com CLIENT01 DC01 site code MCM account labadmin at 192.168.50.10")]
    [InlineData("C:\\guide\\runs\\guide-20261206-100000\\data-light\\sites\\MCM\\hygiene\\site-hygiene-audit.jsonl")]
    [InlineData("Ring 20261129-203640 with the id 8f14e45f-ceea-4672-9a3c-2b8d1c0e6a11")]
    public async Task TheScanLeavesThePublicLabNamesAndWhatTheImagesNeedAlone(string text)
    {
        var (exit, output) = await Scan($"@(Find-IdentifierKinds '{text}').Count", ("GUIDE_OWNER_NAMES", "zzOwnerName"));
        Assert.True(exit == 0 && output.Trim() == "0", output);
    }

    [Fact]
    public async Task TheOwnerNamesComeFromTheEnvironmentAndNeverFromAFile()
    {
        // No file of the repository holds the name of the computer or the profile of the person who builds it.
        var (exit, output) = await Scan("(Get-OwnerNames) -join ','", ("GUIDE_OWNER_NAMES", "zzOwnerName;CM01"));
        Assert.True(exit == 0, output);
        Assert.Contains("zzOwnerName", output, StringComparison.Ordinal);
        // A public lab name is never an owner name.
        Assert.DoesNotMatch(@"(?i)(?:^|,)cm01(?:,|$)", output.Trim());
        var source = Read("tools/guide-capture/IdentifierScan.ps1");
        Assert.Contains("$env:GUIDE_OWNER_NAMES", source, StringComparison.Ordinal);
        Assert.Contains("$env:USERNAME", source, StringComparison.Ordinal);
        Assert.Contains("$env:COMPUTERNAME", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDriverStopsTheCaptureWhenATextOnTheScreenHoldsAnIdentifier()
    {
        var driver = Read("tools/guide-capture/ApdUiDriver.ps1");
        var save = driver[driver.IndexOf("function Save-Shot", StringComparison.Ordinal)..];
        var scan = save.IndexOf("Assert-NoIdentifierOnScreen", StringComparison.Ordinal);
        Assert.True(scan > 0 && scan < save.IndexOf("CopyFromScreen", StringComparison.Ordinal), "Save-Shot must scan the screen texts before it takes the picture.");
        Assert.Contains("Get-ApdScreenTexts", driver, StringComparison.Ordinal);
        Assert.Contains("BoundingRectangleProperty", driver, StringComparison.Ordinal);
        Assert.Contains("TextPattern", driver, StringComparison.Ordinal);
        Assert.Contains("ValuePattern", driver, StringComparison.Ordinal);
        Assert.Contains(".uia.json", driver, StringComparison.Ordinal);
        // The message names the kind and the place, not the text.
        Assert.DoesNotContain("$($t.Text)", driver[driver.IndexOf("function Assert-NoIdentifierOnScreen", StringComparison.Ordinal)..], StringComparison.Ordinal);
        // The scenario script saves its pictures through the same check.
        var scenarios = Read("tools/guide-capture/Capture-Scenarios.ps1");
        Assert.Contains("Assert-NoIdentifierOnScreen", scenarios, StringComparison.Ordinal);
        Assert.Contains("Write-ImageTexts", scenarios, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImageWithNoScannedTextIsNotKeptAndAConsoleImageHoldsTheTextOfItsCommand()
    {
        var driver = Read("tools/guide-capture/ApdUiDriver.ps1");
        var from = driver.IndexOf("function Write-ImageTexts", StringComparison.Ordinal);
        var to = driver.IndexOf("function Save-Shot", StringComparison.Ordinal);
        Assert.True(from > 0 && to > from);
        var folder = Directory.CreateTempSubdirectory("apd-texts-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "fn.ps1"), driver[from..to]);
            var image = Path.Combine(folder, "a.png");
            File.WriteAllText(image, "png");
            var rect = "@(0, 0, 100, 100)";
            var none = "[pscustomobject]@{ Text = 'outside'; Type = 'Text'; X = 500; Y = 500; W = 10; H = 10 }";
            var inside = "[pscustomobject]@{ Text = 'Ready'; Type = 'Text'; X = 5; Y = 5; W = 10; H = 10 }";
            // No text inside the image: the call throws and the image is gone.
            var (emptyExit, emptyOut) = await LabSuiteFreshBuildTests.Powershell($"$ErrorActionPreference = 'Stop'; . '{Path.Combine(folder, "fn.ps1")}'; try {{ Write-ImageTexts '{image}' @({none}) {rect}; 'KEPT' }} catch {{ 'THROWN: ' + $_.Exception.Message; exit 3 }}");
            Assert.Equal(3, emptyExit);
            Assert.Contains("THROWN: No text of the screen lies inside the image a.png", emptyOut, StringComparison.Ordinal);
            Assert.False(File.Exists(image), "An image that no scan read is not kept.");
            Assert.False(File.Exists(image + ".uia.json"));
            // A text inside the image: the sidecar holds it.
            File.WriteAllText(image, "png");
            var (okExit, okOut) = await LabSuiteFreshBuildTests.Powershell($"$ErrorActionPreference = 'Stop'; . '{Path.Combine(folder, "fn.ps1")}'; Write-ImageTexts '{image}' @({inside}) {rect}; 'WRITTEN'");
            Assert.True(okExit == 0 && okOut.Contains("WRITTEN", StringComparison.Ordinal), okOut);
            Assert.Contains("\"Ready\"", File.ReadAllText(image + ".uia.json"), StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }

        // The console window has no UI Automation text: the capture of the help text passes the text of the command, the driver scans it for identifiers before the picture, and the sidecar holds it.
        var save = driver[to..];
        var console = save.IndexOf("$ConsoleTexts", StringComparison.Ordinal);
        Assert.True(console > 0 && console < save.IndexOf("CopyFromScreen", StringComparison.Ordinal), "Save-Shot must scan the console text before it takes the picture.");
        Assert.Contains("Find-IdentifierKinds $line", save, StringComparison.Ordinal);
        var cli = Read("tools/guide-capture/Capture-UpdateAndCli.ps1");
        Assert.Contains("-ConsoleTexts $consoleTexts", cli, StringComparison.Ordinal);
        // The text is the buffer of the console window itself (read by the window), not the output of a second run of the command.
        Assert.Contains("GetBufferContents", cli, StringComparison.Ordinal);
        Assert.DoesNotContain("& $cli --help 2>&1", cli, StringComparison.Ordinal);
        Assert.Contains("ConsoleTexts", Read("tools/guide-capture/GuideLib.ps1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOcrScanFailsClosedForAnImageItCannotCheck()
    {
        var folder = Directory.CreateTempSubdirectory("apd-ocr-").FullName;
        try
        {
            using (var bitmap = new System.Drawing.Bitmap(400, 120))
            {
                using var g = System.Drawing.Graphics.FromImage(bitmap);
                g.Clear(System.Drawing.Color.White);
                bitmap.Save(Path.Combine(folder, "blank.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var script = Capture("Find-ImageIdentifiers.ps1");
            foreach (var extra in new[] { "", "-Mask", "-AllowNoManifest", "-Mask -AllowNoManifest" })
            {
                var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Folder", folder }.Concat(extra.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
                    start.ArgumentList.Add(a);
                using var process = System.Diagnostics.Process.Start(start)!;
                var output = await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                // A blank image gives the OCR no text: the scan says so and exits with 1 (or with 2 when the OCR cannot start). It never says that nothing was found.
                Assert.True(process.ExitCode is 1 or 2, $"[{extra}] exit {process.ExitCode}: {output}");
                Assert.DoesNotContain("No identifier found", output, StringComparison.Ordinal);
                Assert.DoesNotContain("No SID found", output, StringComparison.Ordinal);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheOcrScanKeepsAGuidePartAndTakesTheBackgroundFromTheMedianOfTheStrips()
    {
        var text = Read("tools/guide-capture/Find-ImageIdentifiers.ps1");
        Assert.Contains("function Get-BackgroundColor", text, StringComparison.Ordinal);
        Assert.Contains("median", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("The background colour: the pixel above the line", text, StringComparison.Ordinal);
        // The mask joins only a group of digits, so a GUID that the page needs stays.
        Assert.Contains("[0-9]{6,}-", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[0-9A-Za-z]{3,}-", text, StringComparison.Ordinal);
        // The exit code after -Mask comes from a new scan.
        Assert.Contains("Scan again after the masks", text, StringComparison.Ordinal);
        Assert.Contains("NOMANIFEST", text, StringComparison.Ordinal);
        Assert.Contains("UsersFolder", text, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- H1, H3, H7

    private static readonly Regex SidInText = new(@"S-1-5-21-\d+-\d+-\d+-\d+", RegexOptions.CultureInvariant);

    private static JsonElement Manifest() => JsonDocument.Parse(Read("docs/images/text-manifest.json")).RootElement.Clone();

    /// <summary>
    /// The forms in which a text names the state or the use of a check box with the verb "check" or "tick". The word "checked" alone stays: a status ("Not checked", "2 of 2 checked", "Source NVD, checked 2026-12-07")
    /// and a confirmation ("I checked the list") are no check box. A name that the system or the product creates stays too (Microsoft Configuration Manager Console, Systems by Last Logged On User).
    /// </summary>
    private const string CheckBoxNoun = @"(?:app|application|row|box|item|object|package)(?:s|es)?";

    internal static readonly Regex CheckBoxForms = new(
        @"\b(?:are|is|be|was|were|stay|stays|remain|remains) (?:un)?checked in\b"
        + @"|\b" + CheckBoxNoun + @" (?:that |which )?(?:is |are |was |were |stays? |remains? )?(?:not |no longer )?(?:un)?checked\b(?! again)(?! (?:on|against|with|by|for|at|in the|since)\b)"
        + @"|\b(?:leave|leaves|left|keep|keeps|kept) (?:it|them|this|that|the \w+|all|every \w+) (?:un)?checked\b"
        + @"|\b(?:un)?checked " + CheckBoxNoun + @"\b(?! again)"
        + @"|\b(?:un)?ticked\b|\b(?:un)?tick (?:the|each|every|a|all|it|them|this|that|one|any)\b|\buncheck(?:s|ed|ing)?\b"
        + @"|\bcheck (?:the|each|every|all|this|that|these|those|an?|any|your) (?:check ?)?box(?:es)?\b"
        + @"|\bcheck (?:the|each|every|all|this|an?|any|your) (?:\w+ )?(?:app|application|row|item|object|package)(?:s|es)?\b(?! (?:in|on|with|against|for) (?:the )?(?:site|configmgr|intune|console|server)\b)"
        + @"|\bcheck (?:it|them) to\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The wording that the guide images may not show: the check box forms, the old product names and the console name of the earlier versions. A name that the app creates stays.</summary>
    private static readonly (Regex Pattern, string Use)[] ImageBanned =
    [
        (new Regex(@"(?<!One |right-|double-)\bclick(s|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "select"),
        (CheckBoxForms, "selected, select, clear"),
        (new Regex(@"\bMECM\b|\bMEMCM\b|\bSCCM\b(?! \|)(?! Infrastructure)"), "ConfigMgr"),
        (new Regex(@"\\sccm\$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "ContentShare$ (the share example)"),
        (new Regex(@"(?<!Microsoft )\bConfiguration Manager Console\b|\bConfigMgr\s+[Cc]onsole\b", RegexOptions.CultureInvariant), "Configuration Manager console"),
    ];

    [Fact]
    public void EveryGuideImageHasTheTextsThatTheCaptureRecordedAndNoOtherEntryExists()
    {
        var manifest = Manifest();
        var images = Directory.EnumerateFiles(Path.Combine(Root(), "docs", "images"), "*.png").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();
        var entries = manifest.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(images, entries);
        foreach (var entry in manifest.EnumerateObject())
        {
            Assert.True(entry.Value.GetProperty("Texts").GetArrayLength() > 0, $"{entry.Name} has no recorded text.");
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.GetProperty("Captured").GetString()), $"{entry.Name} has no capture time.");
        }
    }

    [Fact]
    public void NoGuideImageShowsASidAPathUnderUsersOrAnOwnerNameInItsRecordedTexts()
    {
        var bad = new List<string>();
        var owner = (Environment.GetEnvironmentVariable("GUIDE_OWNER_NAMES") ?? "").Split('|', ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var entry in Manifest().EnumerateObject())
            foreach (var text in entry.Value.GetProperty("Texts").EnumerateArray().Select(t => t.GetString() ?? ""))
            {
                if (SidInText.IsMatch(text)) bad.Add($"{entry.Name}: a SID in a text of {text.Length} characters");
                if (Regex.IsMatch(text, @"[\\/]Users[\\/]S-1-", RegexOptions.IgnoreCase)) bad.Add($"{entry.Name}: a path under Users\\<SID>");
                if (owner.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase))) bad.Add($"{entry.Name}: an owner name");
            }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Distinct()));
    }

    [Fact]
    public void NoGuideImageShowsRemovedWording()
    {
        var bad = new List<string>();
        foreach (var entry in Manifest().EnumerateObject())
            foreach (var text in entry.Value.GetProperty("Texts").EnumerateArray().Select(t => t.GetString() ?? ""))
                foreach (var (pattern, use) in ImageBanned)
                    if (pattern.Match(text) is { Success: true } m) bad.Add($"{entry.Name}: '{m.Value}' (write: {use}) in: {(text.Length > 90 ? text[..90] : text)}");
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void TheWordingRulesOfTheImagesFindTheWordsOfTheStaleImages()
    {
        foreach (var text in new[] { "Not ticked", "no box checked", "each checked app", "Show checked applications", "Open the ConfigMgr console", "Click Save", "MECM names", "the SCCM site",
                     "Enabled apps are checked in the App Packager grid for the next action.", "Check the box", "Uncheck all", "Open the Configuration Manager Console", "Show checked rows", "Tick each row", "Check the check box", "The \\fileserver\\sccm$ share" })
            Assert.Contains(ImageBanned, b => b.Pattern.IsMatch(text));
        foreach (var text in new[] { "Not selected", "no box selected", "Show selected applications", "Open the Configuration Manager console", "Right-click the row", "SCCM | Site Servers", "Site code MCM",
                     "Not checked", "CVE check complete. 2 of 2 checked.", "ConfigMgr query complete. 5 of 5 checked.", "I checked the list of objects above and the impact lines.",
                     "Only the selected objects are checked again on the site and planned.", "Source NVD, checked 2026-12-07T04:54:12Z", "Microsoft Configuration Manager Console", "Systems by Last Logged On User", "Logged on users",
                     "Check latest", "Check ConfigMgr", "Check CVEs", "Clear the check box for a 32-bit application.", "Shows a check box in each row. Select it to publish.", "$CallStart.Ticks - 1" })
            Assert.DoesNotContain(ImageBanned, b => b.Pattern.IsMatch(text));
    }

    [Fact]
    public void TheImagesThatTheReviewNamedWereTakenWithTheNewCaptureAndHoldNoPathUnderUsers()
    {
        var manifest = Manifest();
        foreach (var name in new[] { "tools-deployment-helper-options.png", "tools-deployment-helper-deploy.png", "tools-deployment-helper-plan-required.png", "tools-site-hygiene-plan-fix.png",
                     "core-add-result-panel.png", "core-stage-result-log.png", "core-site-file-import.png", "core-site-import.png", "core-one-click-settings.png", "core-settings-wsus.png",
                     "core-packages-export-check-results.png", "tools-site-hygiene-blockers.png" })
        {
            var texts = manifest.GetProperty(name).GetProperty("Texts").EnumerateArray().Select(t => t.GetString() ?? "").ToList();
            Assert.DoesNotContain(texts, t => Regex.IsMatch(t, @"[\\/]Users[\\/]S-", RegexOptions.IgnoreCase));
        }
    }

    [Fact]
    public void NoPageOfTheDocsHoldsASid()
    {
        var bad = new List<string>();
        var files = Directory.EnumerateFiles(Path.Combine(Root(), "docs"), "*.md", SearchOption.AllDirectories).Append(Path.Combine(Root(), "README.md"));
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (SidInText.IsMatch(lines[i])) bad.Add($"{Path.GetRelativePath(Root(), file)}:{i + 1}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void TheCaptureKeepsTheAuditLogOfTheRunOutOfTheProfileAndTheRunbookNamesTheMeasures()
    {
        var lib = Read("tools/guide-capture/GuideLib.ps1");
        // A site that is active moves the settings of the site (the WSUS server) out of the settings file of the run, so the capture does not activate one.
        Assert.DoesNotContain("APP_PACKAGER_SITE", lib, StringComparison.Ordinal);
        Assert.DoesNotContain("APP_PACKAGER_SITE", Read("tools/guide-capture/ApdUiDriver.ps1"), StringComparison.Ordinal);
        Assert.Contains("AuditLogPath = (Join-Path $script:GuideRun", lib, StringComparison.Ordinal);
        var runbook = Read("tools/guide-capture/RUNBOOK.md");
        Assert.Contains("Update-ImageTextManifest.ps1", runbook, StringComparison.Ordinal);
        Assert.Contains("GUIDE_OWNER_NAMES", runbook, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- H1, H3: the paths in the images hold no SID

    private static string Driver() => Capture("ApdUiDriver.ps1");

    [Theory]
    [InlineData("C:\\Users\\LabAdmin\\AppData\\Local\\AppPackager\\Staging\\AddFromWeb\\a", "")]
    [InlineData("C:\\Users\\labadmin", "")]
    [InlineData("C:\\Users\\jdoe\\AppData\\Local", "UsersFolder")]
    [InlineData("C:\\Users\\LabAdminX\\a", "UsersFolder")]
    [InlineData("C:\\Users\\S-1-5-21-1-2-3-4\\a", "Sid,UsersFolder")]
    public async Task TheOcrPatternAllowsThePathOfTheLabAccountAndNoOtherUserPath(string text, string expected)
    {
        var (exit, output) = await Scan($"(Find-IdentifierKinds '{text}' (Get-IdentifierPatterns -UsersFolder)) -join ','");
        Assert.True(exit == 0, output);
        Assert.Equal(expected, output.Trim());
    }

    [Fact]
    public async Task TheProfileModeSavesTheFoldersOfTheProfileOnceCleansThemForARunAndPutsThemBack()
    {
        var temp = Path.Combine(Path.GetTempPath(), "apd-profile-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(temp, "AppPackager", "Staging"));
            File.WriteAllText(Path.Combine(temp, "AppPackager", "settings.json"), "original");
            File.WriteAllText(Path.Combine(temp, "AppPackager", "Staging", "keep.txt"), "x");
            var body = string.Join("; ",
                "$env:COMPUTERNAME = 'CLIENT01'", $"$env:GUIDE_PROFILE_BASE = '{temp}'", "$env:GUIDE_PROFILE_DATA = '1'",
                $". '{Driver()}'",
                "Reset-ApdProfileData",
                $"if (Test-Path '{temp}\\AppPackager\\settings.json') {{ throw 'not cleaned' }}",
                $"if ((Get-Content '{temp}\\AppPackager.guide-save\\settings.json') -ne 'original') {{ throw 'not saved' }}",
                $"Set-Content '{temp}\\AppPackager\\settings.json' 'run one'",
                $"New-Item -ItemType Directory -Force '{temp}\\AppPackagerData\\sites\\MCM' | Out-Null",
                "Reset-ApdProfileData",
                $"if ((Get-Content '{temp}\\AppPackager.guide-save\\settings.json') -ne 'original') {{ throw 'saved again' }}",
                $"New-Item -ItemType Directory -Force '{temp}\\AppPackager\\Staging' | Out-Null; Set-Content '{temp}\\AppPackager\\Staging\\s.txt' 's'; Set-Content '{temp}\\AppPackager\\other.txt' 'o'",
                "Reset-ApdProfileData -KeepStaging",
                $"if (-not (Test-Path '{temp}\\AppPackager\\Staging\\s.txt')) {{ throw 'staging lost' }}",
                $"if (Test-Path '{temp}\\AppPackager\\other.txt') {{ throw 'other kept' }}",
                "if ((Get-ApdUserRoot 'D:\\x') -ne (Join-Path $env:GUIDE_PROFILE_BASE 'AppPackager')) { throw 'user root' }",
                "Restore-ApdProfileData",
                $"if ((Get-Content '{temp}\\AppPackager\\settings.json') -ne 'original') {{ throw 'not restored' }}",
                $"if (-not (Test-Path '{temp}\\AppPackager\\Staging\\keep.txt')) {{ throw 'staging not restored' }}",
                $"if (Test-Path '{temp}\\AppPackagerData') {{ throw 'data folder left' }}",
                $"if (@(Get-ChildItem '{temp}' -Force | Where-Object Name -match 'guide-(save|none)').Count -ne 0) {{ throw 'marker left' }}",
                "'DONE'");
            var (exit, output) = await LabSuiteFreshBuildTests.Powershell(body);
            Assert.True(exit == 0 && output.Contains("DONE", StringComparison.Ordinal), output);
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task OutsideTheProfileModeTheUserRootIsBelowTheDataRootAndNothingIsMoved()
    {
        var (exit, output) = await LabSuiteFreshBuildTests.Powershell(string.Join("; ",
            "$env:COMPUTERNAME = 'CLIENT01'", "Remove-Item Env:\\GUIDE_PROFILE_DATA -ErrorAction SilentlyContinue", $". '{Driver()}'",
            "$r = Get-ApdUserRoot 'D:\\data'", "if ($r -notlike 'D:\\data\\Users\\S-1-5-*') { throw $r }", "Reset-ApdProfileData; Restore-ApdProfileData", "'DONE'"));
        Assert.True(exit == 0 && output.Contains("DONE", StringComparison.Ordinal), output);
    }

    [Fact]
    public void TheCaptureScriptsAskTheDriverForTheUserRootAndNoneBuildsAUsersSidPath()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "tools", "guide-capture"), "Capture-*.ps1").Concat([Capture("GuideLib.ps1")]))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"'Users'|Users\\\$sid|Users/\$sid|Users\\\$\(", RegexOptions.IgnoreCase) && !lines[i].TrimStart().StartsWith('#'))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
        }
        // Capture-Sites, Capture-SiteImport and Capture-SiteFile test the site layout below the data root and keep that path on purpose; they run without the profile mode.
        offenders.RemoveAll(o => o.StartsWith("Capture-Sites.ps1", StringComparison.Ordinal) || o.StartsWith("Capture-SiteImport.ps1", StringComparison.Ordinal) || o.StartsWith("Capture-SiteFile.ps1", StringComparison.Ordinal));
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
        var guide = Read("tools/guide-capture/GuideLib.ps1");
        Assert.Contains("Get-ApdUserRoot $DataRoot", guide, StringComparison.Ordinal);
        var driver = Read("tools/guide-capture/ApdUiDriver.ps1");
        Assert.Contains("Remove-Item Env:\\APP_PACKAGER_DATA_ROOT", driver, StringComparison.Ordinal);
        Assert.Contains("GUIDE_PROFILE_DATA", Read("tools/guide-capture/RUNBOOK.md"), StringComparison.Ordinal);
    }
}
