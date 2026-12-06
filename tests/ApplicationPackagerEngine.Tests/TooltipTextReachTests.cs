using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 5: the text of a tip or a message reaches the rules wherever the program shows it. These tests pin the places
/// that the first scanner missed: a bound member whose text starts with a hole, XAML inside a C# raw string, the casing of "console",
/// the word "tick" in any text the user sees, the full reasons of a blocked Publish all, and the texts that the docs quote.
/// </summary>
public class TooltipTextReachTests
{
    private const string Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string TempRoot(out string ui)
    {
        var root = Path.Combine(Path.GetTempPath(), "q222-scan-" + Guid.NewGuid().ToString("N"));
        ui = Path.Combine(root, "ApplicationPackagerUI");
        Directory.CreateDirectory(ui);
        Directory.CreateDirectory(Path.Combine(root, "ApplicationPackagerEngine"));
        return root;
    }

    private static string SrcRoot() => Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src");

    [Fact]
    public void AnInterpolatedMemberThatStartsWithAHoleIsScanned()
    {
        // ImportSiteSettingsViewModel.ToolTipText is {Label}. {Note} Ticking it ...: the scan skipped every text that starts with a hole.
        var root = TempRoot(out var ui);
        try
        {
            File.WriteAllText(Path.Combine(ui, "P.xaml"), "<Page xmlns=\"" + Xaml + "\"><CheckBox ToolTip=\"{Binding ToolTipText, Converter={StaticResource TipText}, ConverterParameter='Includes this setting in the import.', FallbackValue='Includes this setting in the import.'}\"/></Page>");
            File.WriteAllText(Path.Combine(ui, "VM.cs"), "class VM { public string ToolTipText =>\n        $\"{Label}. {Note} Ticking it copies it from the source site into the active site.\"; public string ValueToolTip => $\"{Label}\"; }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File == "VM.cs" && o.Reason.Contains("tick", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(found, o => o.Id.Contains("{Label}", StringComparison.Ordinal) && o.Reason.Contains("words"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void AnInterpolatedTextThatStartsWithAHoleStillFollowsTheWordForm()
    {
        Assert.Empty(TooltipScanner.TextProblems(TooltipScanner.FlattenHoles("{Label}. {Note} Selecting it copies it from the source site into the active site."), "", checkLength: false));
        Assert.NotEmpty(TooltipScanner.TextProblems(TooltipScanner.FlattenHoles("{Label}. {Note} Ticking it copies it from the source site."), "", checkLength: false));
    }

    [Fact]
    public void AToolTipInXamlInsideACSharpRawStringIsScanned()
    {
        var root = TempRoot(out var ui);
        try
        {
            var quotes = "\"\"\"";
            File.WriteAllText(Path.Combine(ui, "W.cs"), "class W { void F() { var t = XamlReader.Parse(" + quotes + "\n<DockPanel ToolTip=\"{Binding Tip}\" Background=\"Transparent\">\n<TextBlock ToolTip=\"Click here to open the page.\"/>\n<Border ToolTip=\"Shows the row of the matrix for the site.\"/>\n</DockPanel>\n" + quotes + "); } }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File == "W.cs" && o.Line == 3 && o.Reason.Contains("click", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(found, o => o.File == "W.cs" && o.Line != 3);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TheRawStringsOfTheProgramHoldNoBadTip()
    {
        // The real files: PublishMatrixColumns.cs and PublishResultsWindow.xaml.cs hold templates in raw strings.
        var offenders = new List<TooltipOffender>();
        var ui = Path.Combine(SrcRoot(), "ApplicationPackagerUI");
        foreach (var file in Directory.EnumerateFiles(ui, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            TooltipScanner.ScanRawStringXaml(Path.GetRelativePath(ui, file), File.ReadAllText(file), offenders);
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders.Select(o => $"{o.File}:{o.Line} {o.Reason}")));
    }

    [Theory]
    [InlineData("Shows the ConfigMgr Console of the site.")]
    [InlineData("Opens the Configuration Manager Console on this computer.")]
    public void TheConsoleIsWrittenInLowerCase(string tip) => Assert.Contains(TooltipScanner.TextProblems(tip, "", checkLength: false), p => p.Contains("console", StringComparison.Ordinal));

    [Fact]
    public void TheConsoleInLowerCaseIsAccepted() =>
        Assert.DoesNotContain(TooltipScanner.TextProblems("Needs the Configuration Manager console on this computer.", ""), p => p.Contains("Console", StringComparison.Ordinal));

    [Fact]
    public void NoTextOfTheProgramOrTheDocsWritesConsoleWithACapitalOrTick()
    {
        // Every string literal in the source and every line of the user docs: the console is "console", and the user selects, never ticks.
        var root = Compliance.CatalogServiceTests.RepositoryRoot();
        var bad = new List<string>();
        var console = new Regex(@"\b(?:ConfigMgr|Configuration Manager) Console\b", RegexOptions.CultureInvariant);
        var tick = new Regex(@"\b(?:un)?tick(?:ed|ing)\b|\b(?:un)?tick(?:s)? (?:it|them|the|a|each|that)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var literal = new Regex("\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", RegexOptions.CultureInvariant);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                                 && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var isXaml = file.EndsWith(".xaml", StringComparison.Ordinal);
                var texts = isXaml ? [line] : literal.Matches(line).Select(m => m.Value).ToArray();
                foreach (var text in texts)
                    if (console.IsMatch(text) || tick.IsMatch(text)) bad.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {text.Trim()[..Math.Min(100, text.Trim().Length)]}");
            }
        }
        foreach (var doc in Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(doc);
            for (var i = 0; i < lines.Length; i++)
                if (console.IsMatch(lines[i]) || tick.IsMatch(lines[i])) bad.Add($"{Path.GetRelativePath(root, doc)}:{i + 1}: {lines[i].Trim()[..Math.Min(100, lines[i].Trim().Length)]}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void TheTipOfAControlThatIsOffUntilThePlanShowsNamesTheCause()
    {
        const string tip = "Needs the plan on screen. Available only while you review the plan.";
        Assert.Equal(tip, ApplicationPackagerUI.ViewModels.Windows.ChangePlanViewModel.PlanNotShownTip);
        Assert.Empty(TooltipScanner.TextProblems(tip, ""));
        Assert.Empty(TooltipScanner.KindProblems(["CheckBox"], tip));
    }

    private static PublishReadiness Readiness(bool configMgr, bool intune, bool wsus, bool consoleFound, string site, string share, bool intuneSet, string wsusServer) =>
        new(new SystemsInUse { ConfigMgr = configMgr, Intune = intune, Wsus = wsus }, consoleFound, site, share, intuneSet ? "t" : "", intuneSet ? "c" : "", intuneSet, wsusServer);

    [Fact]
    public void ABlockedPublishAllGivesTheFullReasonOfEachSystemForTheStatusLine()
    {
        var line = PublishAllState.BlockedLine(Readiness(true, true, true, consoleFound: false, "", @"\\cm01\share", intuneSet: false, ""));
        Assert.NotNull(line);
        Assert.StartsWith("Publish all is not ready. ConfigMgr: The Configuration Manager console is required.", line);
        Assert.Contains("Intune: Publish requires Intune credentials.", line);
        Assert.Contains("WSUS: Publish requires a WSUS server.", line);
        // The tip stays short: it names the systems and holds no reason.
        var tip = PublishAllState.For(Readiness(true, true, true, false, "", @"\\cm01\share", false, "")).ToolTip;
        Assert.DoesNotContain("required", tip);
        Assert.Null(PublishAllState.BlockedLine(Readiness(true, false, false, true, "MCM", @"\\cm01\share", false, "")));
        Assert.Null(PublishAllState.BlockedLine(Readiness(false, false, false, true, "MCM", @"\\cm01\share", false, "")));
    }

    [Fact]
    public void EveryTextOfTheDocsThatQuotesAReasonOrATipIsTheTextOfTheProgram()
    {
        var root = Compliance.CatalogServiceTests.RepositoryRoot();
        var reasons = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in new[] { "ConfigMgr", "Intune", "WSUS" })
        {
            foreach (var r in new[] { Readiness(true, true, true, false, "MCM", @"\\x\y", true, "w"), Readiness(true, true, true, true, "", @"\\x\y", false, ""), Readiness(true, true, true, true, "MCM", "", true, "w") })
                if (PublishActionState.DestinationGate(d, r) is { } reason) reasons.Add(reason);
        }
        Assert.Equal(5, reasons.Count);
        // The message of Check ConfigMgr (PackagesViewModel, the snackbar) is the one other text that starts like a reason.
        reasons.Add("SiteCode is required. Open Settings.");
        var tips = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mask in Enumerable.Range(1, 7))
            foreach (var ready in new[] { false, true })
            {
                var r = Readiness((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, false, "", "", false, "");
                tips.Add(PublishAllState.For(r).ToolTip);
                tips.Add(PublishAllState.For(Readiness((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, ready, "MCM", @"\\x\y", ready, ready ? "w" : "")).ToolTip);
            }
        tips.Add(PublishAllState.For(new SystemsInUse { ConfigMgr = false, Intune = false, Wsus = false }).ToolTip);
        var starts = new[] { "The Configuration Manager console is required", "SiteCode is required", "Content share root (UNC) is required", "Publish requires Intune credentials", "Publish requires a WSUS server" };
        var tipTexts = new Regex(@"Needs setup before it publishes\.[^`|\r\n]*?(?:Open Settings to set (?:it|each one)\.|Systems in Use\.)");
        var notReady = new Regex(@"Not ready: [^`|\r\n]*?Open Settings to set (?:it|each one)\.");
        foreach (var doc in new[] { "docs/core/packages.md", "docs/core/publish-to-configmgr.md", "docs/core/publish-to-intune.md", "docs/troubleshooting.md", "docs/reference/error-messages.md" })
        {
            var text = File.ReadAllText(Path.Combine(root, doc.Replace('/', Path.DirectorySeparatorChar)));
            foreach (Match m in tipTexts.Matches(text))
                Assert.True(tips.Contains(m.Value), $"{doc} quotes a tip that the program never writes: {m.Value}");
            foreach (Match m in notReady.Matches(text))
                Assert.True(tips.Any(t => t.EndsWith(m.Value, StringComparison.Ordinal)), $"{doc} quotes a Not ready line that the program never writes: {m.Value}");
            foreach (var start in starts)
                foreach (var at in AllIndexes(text, start))
                    Assert.True(reasons.Any(r => string.CompareOrdinal(text, at, r, 0, r.Length) == 0), $"{doc} quotes a reason that differs from the program: {text[at..Math.Min(text.Length, at + 90)]}");
        }
    }

    private static IEnumerable<int> AllIndexes(string text, string value)
    {
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal)) yield return i;
    }
}
