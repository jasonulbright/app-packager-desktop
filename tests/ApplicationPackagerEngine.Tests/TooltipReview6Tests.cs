using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 6. Each test pins one finding: the scanner reaches the tip sources, the word-form rules read a clause, the banned words
/// of the lexicon, the single console spelling, the tips of the buttons that an operation turns off, the texts of Systems in use and Supersedence, and the docs.
/// </summary>
public class TooltipReview6Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string TempRoot(out string ui, out string engine)
    {
        var root = Path.Combine(Path.GetTempPath(), "q222-r6-" + Guid.NewGuid().ToString("N"));
        ui = Path.Combine(root, "ApplicationPackagerUI");
        engine = Path.Combine(root, "ApplicationPackagerEngine");
        Directory.CreateDirectory(ui);
        Directory.CreateDirectory(engine);
        return root;
    }

    private static PublishReadiness Readiness(bool configMgr, bool intune, bool wsus, bool consoleFound, string site, string share, bool intuneSet, string wsusServer) =>
        new(new SystemsInUse { ConfigMgr = configMgr, Intune = intune, Wsus = wsus }, consoleFound, site, share, intuneSet ? "t" : "", intuneSet ? "c" : "", intuneSet, wsusServer);

    // ----------------------------------------------------------------------------------------------------------------- finding 5 and 6: reach

    [Fact]
    public void ATypeThatFillsAPrivateTipFieldOfAViewModelIsScanned()
    {
        // PackagesViewModel keeps the text of the tip in _publishAllBaseTip, and no XAML binding reads that name. The type that fills it is still a tip source.
        var root = TempRoot(out var ui, out var engine);
        try
        {
            File.WriteAllText(Path.Combine(ui, "VM.cs"), "class VM { private string _baseTip = \"\";\n void R() {\n (A, _baseTip, B) = SourceState.For(1);\n } }");
            File.WriteAllText(Path.Combine(engine, "SourceState.cs"), "static class SourceState { public static (bool, string, int) For(int x) { if (x == 0) return (false, \"Click here to open the page.\", 1); return (true, \"Shows the plan for the site.\", 1); } }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File.EndsWith("SourceState.cs", StringComparison.Ordinal) && o.Reason.Contains("click", StringComparison.OrdinalIgnoreCase));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TheTipSourceTypesOfTheProgramIncludeThePublishStates()
    {
        var ui = Path.Combine(Root(), "src", "ApplicationPackagerUI");
        var texts = Directory.EnumerateFiles(ui, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Select(File.ReadAllText).ToList();
        var types = TooltipScanner.TipSourceTypes(texts, _ => null);
        Assert.Contains("PublishAllState", types.Keys);
        // The engine file of each source type exists, so a rename of the type breaks this test and not the scan only.
        foreach (var type in new[] { "PublishAllState" })
            Assert.Contains(Directory.EnumerateFiles(Path.Combine(Root(), "src", "ApplicationPackagerEngine"), "*.cs", SearchOption.AllDirectories), f => Regex.IsMatch(File.ReadAllText(f), $@"\bclass\s+{type}\b"));
    }

    [Fact]
    public void ATipSourceTypeThatNoViewModelFillsIsFoundByTheCheck()
    {
        // The test above fails when the assignment is renamed so that the name no longer ends in Tip, ToolTip, Hint or Reason.
        Assert.Empty(TooltipScanner.TipSourceTypes(["class VM {\n void R() {\n (A, _name, B) = SourceState.For(1);\n } }"], _ => null));
        Assert.Contains("SourceState", TooltipScanner.TipSourceTypes(["class VM {\n void R() {\n (A, _baseTip, B) = SourceState.For(1);\n } }"], _ => null).Keys);
    }

    [Theory]
    [InlineData("ExportCheckResultsTipFor", true)]
    [InlineData("ExportCheckResultsToolTip", true)]
    [InlineData("_publishAllBaseTip", true)]
    [InlineData("StatusFilterToolTip", true)]
    [InlineData("CheckLatestToolTipText", true)]
    [InlineData("Tip", true)]
    [InlineData("Multiply", false)]
    [InlineData("TipsAndTricks", false)]
    [InlineData("StatusText", false)]
    public void ATipMemberNameCoversEveryHelperThatReturnsATip(string name, bool expected) => Assert.Equal(expected, TooltipScanner.IsTipMemberName(name));

    [Fact]
    public void AStringMethodWithATipNameAndParametersIsScanned()
    {
        var root = TempRoot(out var ui, out _);
        try
        {
            File.WriteAllText(Path.Combine(ui, "VM.cs"), "class VM { internal static string SaveTipFor(bool x) =>\n  x ? \"Click here to save the list.\" : \"Needs the running operation to finish first.\"; }");
            Assert.Contains(TooltipScanner.ScanCode(ui), o => o.File == "VM.cs" && o.Reason.Contains("click", StringComparison.OrdinalIgnoreCase));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TheExportTipSaysListedNoApplications()
    {
        Assert.Equal("Needs rows to save. The last Check ConfigMgr run listed no applications.", PackagesViewModel.ExportCheckResultsTipFor(false, false, checkRan: true));
        Assert.DoesNotContain("no application.", PackagesViewModel.ExportCheckResultsTipFor(false, false, checkRan: true));
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 7 and 8: word form

    [Theory]
    [InlineData("Saves the list to disk and reload it.")]
    [InlineData("Saves the name or path and reload it.")]
    [InlineData("Saves the list to the site and reload the grid.")]
    [InlineData("Copies the name to the clipboard and close the window.")]
    [InlineData("Saves the list, then reload and sort it.")]
    [InlineData("Saves the list and then reload it.")]
    [InlineData("Saves the list, then quickly reload it.")]
    [InlineData("Saves the list, then also quickly reload it.")]
    [InlineData("Saves the list and then always reload it.")]
    public void AnAndThatJoinsABaseVerbToAThirdPersonVerbIsRefusedAfterAnyNoun(string tip) =>
        Assert.Contains(TooltipScanner.WordFormProblems(tip), p => p.Contains("joins a base verb", StringComparison.Ordinal));

    [Theory]
    [InlineData("Opens the page to filter the list and sort it.")]
    [InlineData("Shows the list so you can validate and preview it.")]
    [InlineData("Saves the list so that you can then reload and sort it.")]
    [InlineData("Saves the list so that you can then quickly reload and sort it.")]
    public void AnAndAfterAnInfinitiveOrAModalPasses(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Request approval of the plan.")]
    [InlineData("Suggest a name for the site.")]
    [InlineData("Reply to the prompt.")]
    [InlineData("Supply the share path.")]
    [InlineData("Report errors to the log.")]
    [InlineData("Embed the manifest in the package.")]
    [InlineData("Embed manifest files in the package.")]
    [InlineData("Supply values for the site.")]
    [InlineData("Suggest names for the site.")]
    public void AnInstructionThatEndsLikeANounOrAnAdverbIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Estimated installation time in minutes that the deployment type shows.")]
    [InlineData("Shipped templates cannot be changed.")]
    [InlineData("Locally saved settings stay on this computer.")]
    public void AParticipleOnTheListStartsATipAboutAValue(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip).Where(p => p.Contains("no third-person form", StringComparison.Ordinal)));

    [Fact]
    public void AWordThatOnlyEndsInEdOrLyIsNotANounStart()
    {
        Assert.Contains(TooltipScanner.WordFormProblems("Embedded files show in the list."), p => p.Contains("no third-person form", StringComparison.Ordinal));
        Assert.Contains(TooltipScanner.WordFormProblems("Quickly opens the page of the site."), p => p.Contains("no third-person form", StringComparison.Ordinal));
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 15, 17, 18: words

    [Theory]
    [InlineData("Shows the checked rows of the list.")]
    [InlineData("Clears each unchecked row of the list.")]
    [InlineData("Selects the box. Uncheck it to remove the row.")]
    [InlineData("Needs the login of the site account.")]
    [InlineData("Uses the log-in of the site account.")]
    [InlineData("Shows the logon name of the account.")]
    [InlineData("Needs the ConfigMgr console on this computer.")]
    [InlineData("Needs the Configuration Manager Console on this computer.")]
    [InlineData("Shows the ticks of the rows in the list.")]
    public void ABannedWordOfTheLexiconIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.TextProblems(tip, "", checkLength: false));

    [Theory]
    [InlineData("Shows the settings per machine in the list.")]
    [InlineData("Opens the row of the list on a double-click.")]
    [InlineData("Needs the Configuration Manager console on this computer.")]
    [InlineData("Needs a SQL login or a Windows login for the site database.")]
    [InlineData("Selects the box. Run Check ConfigMgr to look up each selected application.")]
    public void AWordOfTheLexiconThatIsAllowedPasses(string tip) => Assert.Empty(TooltipScanner.TextProblems(tip, "", checkLength: false));

    /// <summary>
    /// The words of a check box that the style of the product bans: tick (every form), uncheck, and "checked" for a check box ("a box checked", "checked rows",
    /// "already checked", "Check the rows"). A check box is selected or cleared (Learn: ctrl-check-boxes). "checked" for a validation ("Not checked",
    /// "is checked again", "CVEs checked (UTC)") stays: it does not match these patterns.
    /// </summary>
    internal static readonly Regex[] CheckBoxWords =
    [
        new(@"(?<![.\w])(?:un)?tick(?:s|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\buncheck(?:s|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b(?:box|boxes)\s+checked\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\bchecked\s+(?:box|boxes|row|rows|pair|pairs|collection|collections|application|applications|group|groups|finding|findings)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b(?:already|or)\s+checked\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\bchecked\s+or\s+(?:not|cleared|unchecked)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"(?:^|[.!?]\s+|\d\.\s+)Checks?\s+(?:the|each|every|all)\s+(?:rows?|boxes|box|pairs?|collections?|applications?|groups?|findings?)\b", RegexOptions.Multiline | RegexOptions.CultureInvariant),
        new(@"\b[Cc]hecks?\s+every\s+(?:row|pair|collection|application|group|finding)\b", RegexOptions.CultureInvariant),
        new(@"\bchecks?\s+(?:or|and)\s+(?:clears?|selects?|unchecks?)\b|\b(?:selects?|clears?)\s+or\s+checks?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\bchecks?\s+(?:the|each|every|all|any|only(?:\s+the)?)\s+(?:[A-Za-z*-]+\s+){0,3}?(?:box|boxes|options|apps|rows?|pairs?|groups|findings)\b(?![^.]*\bagain\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
    ];

    private static IEnumerable<string> DocFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root(), "docs"), "*.md", SearchOption.AllDirectories).Append(Path.Combine(Root(), "README.md"));

    [Fact]
    public void NoTextOfTheProgramUsesTheBannedCheckBoxWords()
    {
        // Every string literal (also a raw or multi-line one), every XAML attribute value and text node, and every script line that a user can read.
        var bad = ProgramTexts.All(Root(), scripts: true).SelectMany(piece => CheckBoxWords.SelectMany(rx => piece.Find(rx))).Distinct().ToList();
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void NoPageOfTheDocsUsesTheBannedCheckBoxWords()
    {
        var bad = new List<string>();
        foreach (var file in DocFiles())
        {
            var text = File.ReadAllText(file);
            foreach (var rx in CheckBoxWords)
                foreach (Match m in rx.Matches(text))
                    bad.Add($"{Path.GetRelativePath(Root(), file)}:{1 + text.AsSpan(0, m.Index).Count('\n')}: {m.Value.Trim()}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Theory]
    [InlineData("Tick all rows in the list.")]
    [InlineData("Tick boxes to include the rows.")]
    [InlineData("Shows the ticks of the list.")]
    [InlineData("Ticked rows stay in the list.")]
    [InlineData("Ticks (the marks) show.")]
    [InlineData("Tick")]
    [InlineData("Unchecks every row.")]
    [InlineData("A row with no box checked is skipped.")]
    [InlineData("Staged, already checked.")]
    [InlineData("Check the rows to publish.")]
    [InlineData("1. Check the applications in the list.")]
    [InlineData("Ctrl+A checks every row that the grid shows.")]
    [InlineData("Check the apps to leave out of later discoveries. Nothing changed.")]
    [InlineData("Press Space to check or clear the selected row.")]
    [InlineData("Space checks or clears the selected pair.")]
    [InlineData("A code that every non-empty choice carries, checked or not.")]
    [InlineData("Select or check an application first.")]
    [InlineData("Check the probe box on the Options tab.")]
    [InlineData("4. Check the options: Use UTC instead of local time.")]
    [InlineData("It checks every visible row, then clears the others.")]
    [InlineData("To check only the rows that have an update, select Select updates.")]
    public void TheCheckBoxWordsCatchEveryFormOfTheWords(string text) => Assert.Contains(CheckBoxWords, rx => rx.IsMatch(text));

    [Theory]
    [InlineData("Not checked")]
    [InlineData("A required signature is checked again at publish.")]
    [InlineData("CVEs checked (UTC)")]
    [InlineData("One Click checks the applications that you track.")]
    [InlineData("The row is selected. Select the check box.")]
    [InlineData("Check latest looks up the version.")]
    [InlineData("Checks the selected findings again on the site, then shows the plan.")]
    [InlineData("The page checks the collection again when it writes.")]
    public void TheCheckBoxWordsLeaveAValidationAlone(string text) => Assert.DoesNotContain(CheckBoxWords, rx => rx.IsMatch(text));

    [Fact]
    public void TheProgramWritesTheConsoleWithOneSpelling()
    {
        // LX-014: the Learn name is "Configuration Manager console", and the lexicon allows no other spelling in a text of the program. The reason of a blocked destination, the tip of
        // Check ConfigMgr and the Settings text all use it.
        var reason = PublishActionState.DestinationGate("ConfigMgr", Readiness(true, true, true, consoleFound: false, "MCM", @"\\x\y", true, "w"));
        Assert.Equal("The Configuration Manager console is required. It is not detected on this workstation.", reason);
        var state = PublishActionState.For(Readiness(true, false, false, consoleFound: false, "MCM", @"\\x\y", false, ""));
        Assert.Contains("Configuration Manager console", state.CheckMecmToolTip);
        // This reads the strings of the C# files (also raw and multi-line ones), the XAML files and the scripts, as ProgramTexts does.
        var wrong = new Regex(@"ConfigMgr\s+console\b|(?:Configuration\s+Manager|ConfigMgr)\s+Console\b", RegexOptions.CultureInvariant);
        var bad = ProgramTexts.All(Root(), scripts: true).SelectMany(piece => piece.Find(wrong)).Distinct().ToList();
        Assert.True(bad.Count == 0, "A text of the program says ConfigMgr console or Console; write Configuration Manager console:" + Environment.NewLine + string.Join(Environment.NewLine, bad));
    }

    /// <summary>The prose of a doc line: the line without code spans, quoted text and link targets. A table row, a fenced block and a heading marker give no prose.</summary>
    internal static IEnumerable<(string File, int Line, string Prose)> ProseLines(string root, IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            var fence = false;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                if (fence || lines[i].TrimStart().StartsWith('|')) continue;
                yield return (Path.GetRelativePath(root, file), i + 1, Regex.Replace(lines[i], @"`[^`]*`|""[^""]*""|\[[^\]]*\]\([^)]*\)", m => new string(' ', m.Length)));
            }
        }
    }

    [Fact]
    public void ADocNamesTheConsoleInFullOnceAndTheConsoleAfterwards()
    {
        // LX-010 and LX-014: the first mention of the console in the prose of a page is "Configuration Manager console" (the Learn name); later mentions of that page say "the console".
        // "ConfigMgr console" is no Learn name and is refused in every place of a doc (prose, table, quote and code span). A table row quotes a label or a message of the program, a code
        // span and a quoted text are the words of the program, and a link (the title of a Learn page and its target) is no text of the page, so none of them is a first mention.
        var full = new Regex(@"\bConfiguration Manager console\b", RegexOptions.CultureInvariant);
        var wrong = new Regex(@"\bConfigMgr\s+console\b", RegexOptions.CultureInvariant);
        var bad = new List<string>();
        foreach (var file in DocFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in wrong.Matches(text))
                bad.Add($"{Path.GetRelativePath(Root(), file)}:{1 + text.AsSpan(0, m.Index).Count('\n')}: ConfigMgr console");
        }
        foreach (var group in ProseLines(Root(), DocFiles()).GroupBy(l => l.File))
        {
            var again = group.Where(l => full.IsMatch(l.Prose)).Skip(1).ToList();
            bad.AddRange(again.Select(l => $"{l.File}:{l.Line}: the full name again; write the console"));
        }
        Assert.True(bad.Count == 0, "Write Configuration Manager console at the first mention in the prose of a page, and the console afterwards:" + Environment.NewLine + string.Join(Environment.NewLine, bad));
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 1 to 4: the reasons of a blocked Review publish

    [Fact]
    public void ABlockedReviewPublishGivesTheFullReasonOfEachSystemInOneLineThatNamesTheButton()
    {
        var line = PublishAllState.BlockedLine(Readiness(true, true, true, consoleFound: false, "", @"\\cm01\share", intuneSet: false, ""));
        Assert.NotNull(line);
        Assert.StartsWith("Review publish is not ready. ConfigMgr: The Configuration Manager console is required.", line);
        Assert.Contains("Intune: Publish requires Intune credentials.", line);
        Assert.Contains("WSUS: Publish requires a WSUS server.", line);
        Assert.DoesNotContain("Publish all", line);
        Assert.Null(PublishAllState.BlockedLine(Readiness(true, false, false, true, "MCM", @"\\cm01\share", false, "")));
    }

    [Fact]
    public void ThePackagesPageHasALineOfItsOwnForTheReasonsAndTheWorkbenchBodyToo()
    {
        var packages = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.xaml");
        Assert.Matches(@"x:Name=""txtPublishBlocked""[^>]*Text=""\{Binding PublishBlockedText\}""", packages);
        Assert.Contains("HasPublishBlockedText", packages);
        var workbench = Read("src/ApplicationPackagerUI/Views/Windows/WorkbenchWindow.xaml");
        Assert.Matches(@"x:Name=""txtPublishBlocked""[^>]*Text=""\{Binding PublishBlockedText\}""", workbench);
        var viewModel = Read("src/ApplicationPackagerUI/ViewModels/Windows/WorkbenchWindowViewModel.cs");
        Assert.Contains("PublishAllState.BlockedLine(readiness) is { } reasons ? state.ToolTip + \" \" + reasons", viewModel);
        // The status line is never the carrier of the reasons.
        Assert.DoesNotContain("ShowPublishAllReasons", Read("src/ApplicationPackagerUI/ViewModels/Pages/PackagesViewModel.cs"));
    }

    [Fact]
    public void TheDocsSayWhereTheReasonsShow()
    {
        foreach (var doc in new[] { "docs/core/packages.md", "docs/core/publish-to-configmgr.md", "docs/core/publish-to-intune.md" })
        {
            var text = Read(doc);
            Assert.DoesNotContain("Publish all is not ready", text);
            Assert.DoesNotContain("Status line: `Review publish", text);
            Assert.DoesNotContain("the status line of the page shows", text);
            Assert.Contains("Review publish is not ready", text);
        }
        var troubleshooting = Read("docs/troubleshooting.md");
        Assert.DoesNotContain("starts with `Review publish:`", troubleshooting);
        Assert.DoesNotContain("with its reason", troubleshooting);
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 9: buttons that an operation turns off

    [Fact]
    public void EveryButtonThatAnOperationTurnsOffGivesTheCauseAsItsTip()
    {
        var viewModel = (PackagesViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
        typeof(PackagesViewModel).GetField("_isOperationRunning", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(viewModel, true);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.CheckLatestToolTip);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.CheckCvesToolTip);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.StageToolTip);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.OneClickToolTip);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.DiscoverNotSelectedToolTip);
        Assert.Equal(PackagesViewModel.OperationRunningTip, viewModel.DiscoverAllToolTip);
        typeof(PackagesViewModel).GetField("_isOperationRunning", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(viewModel, false);
        Assert.StartsWith("Looks up the latest version", viewModel.CheckLatestToolTip);
        Assert.StartsWith("Stages the installer content", viewModel.StageToolTip);
        Assert.DoesNotContain("Configure", viewModel.OneClickToolTip);
        Assert.DoesNotContain("apps", viewModel.OneClickToolTip);
        Assert.DoesNotContain("Stage / Publish", viewModel.OneClickToolTip);
    }

    [Fact]
    public void TheButtonsOfThePageBindTheirTipToTheCause()
    {
        var packages = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.xaml");
        foreach (var name in new[] { "CheckLatestToolTip", "CheckCvesToolTip", "StageToolTip", "OneClickToolTip" })
            Assert.Contains("{Binding " + name + ",", packages);
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        Assert.Contains("{Binding DiscoverNotSelectedToolTip,", settings);
        Assert.Contains("{Binding DiscoverAllToolTip,", settings);
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 10 and 11: Systems in use

    [Fact]
    public void TheTipsOfTheSystemsInUseBoxesSayWhatSelectingDoesAndTheSetupHintsAgree()
    {
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        var setup = Read("src/ApplicationPackagerUI/Views/Windows/SetupWindow.xaml");
        string Tip(string xaml, string id) => Regex.Match(xaml, @"AutomationId=""" + id + @"""[^>]*?ToolTip=""(?<t>[^""]*)""", RegexOptions.Singleline).Groups["t"].Value is { Length: > 0 } t ? t
            : Regex.Match(xaml, @"ToolTip=""(?<t>[^""]*)""[^>]*?AutomationId=""" + id + @"""", RegexOptions.Singleline).Groups["t"].Value;
        var configMgr = Tip(settings, "chkSystemsConfigMgr");
        var intune = Tip(settings, "chkSystemsIntune");
        var wsus = Tip(settings, "chkSystemsWsus");
        Assert.Contains("Check ConfigMgr", configMgr);
        Assert.Contains("ConfigMgr", configMgr);
        Assert.Contains("Intune column", intune);
        Assert.Contains("WSUS Updates", wsus);
        Assert.Equal(configMgr, Tip(setup, "chkSetupConfigMgr"));
        Assert.Equal(intune, Tip(setup, "chkSetupIntune"));
        Assert.Equal(wsus, Tip(setup, "chkSetupWsus"));
        // The visible hint under each box of the setup window is the tip of the box.
        foreach (var hint in new[] { configMgr, intune, wsus })
            Assert.Contains("Text=\"" + hint + "\"", setup);
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 12 and 13: Supersedence

    [Fact]
    public void NoTextSaysThatIntuneSupersedenceIsMissing()
    {
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        Assert.DoesNotContain("not available in APD", settings);
        Assert.DoesNotContain("unavailable in APD", settings);
        Assert.Contains("Intune uses this mode without that rule.", settings);
        // The code that makes the claim false: the Intune deployment calls the supersedence flow.
        Assert.Contains("IntuneSupersedenceFlow", Read("src/ApplicationPackagerUI/Services/IntuneDeploymentService.cs"));
        foreach (var doc in new[] { "docs/core/publish-to-intune.md", "docs/reference/settings.md", "docs/core/settings-page.md", "docs/specs/supersedence.md", "docs/reference/tests-and-lab-checks.md" })
        {
            var text = Read(doc);
            Assert.DoesNotContain("Intune supersedence is not available", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Intune supersedence is unavailable", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not available in APD", text, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("the new app can supersede the older version in the tenant", Read("docs/core/publish-to-intune.md"));
        Assert.Contains("The same mode and the same answers apply to an Intune publish", Read("docs/reference/settings.md"));
    }

    [Fact]
    public void TheInfoTipOfTheSupersedenceDefaultsNamesTheShippedValuesAndTheQuestion()
    {
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        Assert.DoesNotContain("Applies the shipped values", settings);
        Assert.Contains("The shipped values are Minimum and Off.", settings);
        Assert.Contains("A run asks before it supersedes", settings);
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 16 and 21: wording

    [Fact]
    public void TheNoteOfTheServerRowDoesNotRepeatTheSelectionSentence()
    {
        var note = Read("src/ApplicationPackagerEngine/Services/SiteSettingsImport.cs");
        Assert.DoesNotContain("Select it only when", note);
        var tip = Read("src/ApplicationPackagerUI/ViewModels/Windows/ImportSiteSettingsViewModel.cs");
        Assert.Contains("Selecting it copies it from the source site", tip);
    }

    [Fact]
    public void TheMenuTipOfTheWebDeployTemplateNamesOneEntry()
    {
        var mock = Read("src/ApplicationPackagerUI/Views/Styles/Mock.WebDeploy.xaml");
        Assert.Contains("Opens the menu with Save and open in Workbench.", mock);
        Assert.DoesNotContain("more save choices", mock);
    }

    // ----------------------------------------------------------------------------------------------------------------- finding 19: the retry of Register

    [Fact]
    public void RegisterRetriesOnlyTheTypeThatFailedBefore() => StaTestHelper.Run(() =>
    {
        var state = new TipDefaults.State();
        var calls = new List<Type>();
        var failContent = true;
        void Override(Type type)
        {
            calls.Add(type);
            if (type == typeof(System.Windows.FrameworkContentElement) && failContent) throw new InvalidOperationException("first call fails");
        }
        Assert.Throws<InvalidOperationException>(() => TipDefaults.Register(Override, state));
        Assert.True(state.FrameworkDone);
        Assert.False(state.ContentDone);
        failContent = false;
        calls.Clear();
        TipDefaults.Register(Override, state);
        Assert.Equal([typeof(System.Windows.FrameworkContentElement)], calls);
        Assert.True(state.ContentDone);
        calls.Clear();
        TipDefaults.Register(Override, state);
        Assert.Empty(calls);
    });
}
