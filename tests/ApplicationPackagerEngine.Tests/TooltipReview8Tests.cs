using System.Text.RegularExpressions;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 8 (F1 to F11). F1 (the spelling of the console), F3 (check box words in the docs), F8 (the "then" rule) and F11 (the real Workbench window)
/// are pinned in TooltipReview6Tests and TooltipReview7Tests, which this review changed. The tests here pin F2, F5, F6, F7, F9 and F10.
/// </summary>
public class TooltipReview8Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static List<string> Strings(string source) => ProgramTexts.InCSharp("a.cs", source).Select(p => p.Text).ToList();

    // ----------------------------------------------------------------------------------------------------------------- F2

    [Fact]
    public void TheNoteOfDismissWithNoRowSelectedTellsTheReaderToSelectNotToCheck()
    {
        Assert.Equal("Select the apps to leave out of later discoveries. Nothing changed.", DiscoveryDialogViewModel.NothingCheckedToDismiss);
        Assert.Equal("Select at least one app, or select Enable all.", DiscoveryDialogViewModel.NothingCheckedToEnable);
        Assert.Contains("`" + DiscoveryDialogViewModel.NothingCheckedToDismiss + "`", Read("docs/core/discover-unmanaged-software.md"));
        // The class of the hole: a noun that the list of check box words did not know.
        Assert.Contains(TooltipReview6Tests.CheckBoxWords, rx => rx.IsMatch("Check the apps to leave out."));
        Assert.Contains(TooltipReview6Tests.CheckBoxWords, rx => rx.IsMatch("Check the options on the tab."));
    }

    // ----------------------------------------------------------------------------------------------------------------- F5

    [Fact]
    public void AVerbatimStringThatStartsWithAnEscapedQuoteIsNotARawString()
    {
        // @"""Tick"" is a verbatim string; the reader took the three quotes for a raw string and swallowed the code up to the next three quotes.
        var found = Strings("var a = @\"\"\"Tick\"\" box\"; var b = \"after\";");
        Assert.Equal(["\"Tick\" box", "after"], found);
        Assert.Equal(["\"", "after"], Strings("var c = @\"\"\"\"; var d = \"after\";"));
        Assert.Equal(["x", "after"], Strings("var e = @\"x\"; var f = \"after\";"));
        Assert.Equal(["after"], Strings("var g = @\"\"; var h = \"after\";"));
        // A raw string still is one.
        Assert.Equal(["Tick \"quoted\" here"], Strings("var i = \"\"\"Tick \"quoted\" here\"\"\";"));
    }

    // ----------------------------------------------------------------------------------------------------------------- F6

    [Fact]
    public void TheReaderOfAScriptSkipsEveryFormOfComment()
    {
        var script = string.Join("\n",
            "<#",
            ".SYNOPSIS",
            "  Sets the logon rule.",
            "#>",
            "$a = 'text # not a comment'   # a comment with logon",
            "Write-Output \"Run this\" # logon",
            "$b = @\"",
            "here # text",
            "\"@",
            "if ($x) { # logon in a comment",
            "  throw 'Run it. #2' }",
            "<# one line logon #> $c = 'after'");
        var text = ProgramTexts.InScript("a.ps1", script).Text;
        Assert.DoesNotContain("logon", text);
        Assert.DoesNotContain("SYNOPSIS", text);
        Assert.Contains("'text # not a comment'", text);
        Assert.Contains("\"Run this\"", text);
        Assert.Contains("here # text", text);
        Assert.Contains("'Run it. #2'", text);
        Assert.Contains("$c = 'after'", text);
        // The line numbers stay.
        Assert.Equal(script.Count(c => c == '\n'), text.Count(c => c == '\n'));
        var piece = ProgramTexts.InScript("a.ps1", "# Tick\n$x = 'Tick'\n");
        Assert.Equal(["a.ps1:2: $x = 'Tick'"], piece.Find(TooltipReview6Tests.CheckBoxWords[0]));
    }

    [Fact]
    public void NoScriptOfTheProgramHasABannedWordInAComment()
    {
        // New-AutorunDisableBaseline.ps1 and New-RDPHardeningBaseline.ps1 say "logon" in the help block. The help block is no text of the program, so the scan skips it.
        var all = ProgramTexts.All(Root(), scripts: true).Where(p => p.Path.EndsWith(".ps1", StringComparison.Ordinal)).ToList();
        Assert.True(all.Count >= 16 && all.Count <= 200, all.Count.ToString());
        var autorun = all.Single(p => p.Path.EndsWith("New-AutorunDisableBaseline.ps1", StringComparison.Ordinal));
        Assert.DoesNotContain("logon", autorun.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Run this from a computer with the Configuration Manager console installed.", autorun.Text);
    }

    // ----------------------------------------------------------------------------------------------------------------- F7

    [Fact]
    public void TheReaderOfXamlHasNoTextNodeThatStartsInsideAnAttributeValue()
    {
        var xaml = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">"
            + "<TextBlock x:Name=\"Tick\" ToolTip=\"Opens a > b.\" Text=\"{Binding Name}\">Shown text</TextBlock><!-- Tick > --></Grid>";
        var texts = ProgramTexts.InXaml("a.xaml", xaml).Select(p => p.Text).ToList();
        Assert.Equal(["Opens a > b.", "{Binding Name}", "Shown text"], texts);
    }

    [Fact]
    public void TheReaderOfJsonGivesTheTextFieldsAndTheLineOfEach()
    {
        var json = "{\n  \"Id\": \"x\",\n  \"Pattern\": \"Tick\",\n  \"Controls\": [ { \"Label\": \"Languages\", \"Tooltip\": \"Installs the languages checked here.\" } ],\n  \"Description\": \"Space checks or clears the row.\"\n}";
        var pieces = ProgramTexts.InJson("d.json", json).ToList();
        Assert.Equal(["Languages", "Installs the languages checked here.", "Space checks or clears the row."], pieces.Select(p => p.Text).ToList());
        Assert.Equal([4, 4, 5], pieces.Select(p => p.Line).ToList());
        Assert.Contains(pieces, p => TooltipReview6Tests.CheckBoxWords.Any(rx => rx.IsMatch(p.Text)));
    }

    /// <summary>True when the root object of the definition file holds a text for Application or for Vendor. The file is read as JSON, without the reader of the scan.</summary>
    private static bool NamesItsApplicationOrItsVendor(string file)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        return new[] { "Application", "Vendor" }.Any(key =>
            document.RootElement.TryGetProperty(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()));
    }

    [Fact]
    public void TheScanOfTheProgramReadsTheDefinitionsTheCatalogEntriesTheTemplatesAndTheQueries()
    {
        var all = ProgramTexts.All(Root(), scripts: true).ToList();
        var json = all.Where(p => p.Path.EndsWith(".json", StringComparison.Ordinal)).ToList();
        // Every definition of the catalog that has a text is in the scan. The folder is listed here and each file is read as JSON here, not through the reader of the
        // scan: a definition has a text when it names its application or its vendor. So a reader that loses a key cannot take its own files out of the expected list,
        // and no number of files is fixed.
        var definitions = Directory.GetFiles(Path.Combine(Root(), "src", "ApplicationPackagerEngine", "Definitions"), "*.json");
        Assert.NotEmpty(definitions);
        var scanned = json.Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var withText = definitions.Where(NamesItsApplicationOrItsVendor).Select(file => Path.GetRelativePath(Root(), file)).ToList();
        Assert.NotEmpty(withText);
        var missed = withText.Where(relative => !scanned.Contains(relative)).ToList();
        Assert.True(missed.Count == 0, "Definitions that the scan did not read: " + string.Join(", ", missed));
        var reader = json.Where(p => p.Path.EndsWith("adobereader.json", StringComparison.Ordinal)).ToList();
        Assert.Contains(reader, p => p.Text.StartsWith("Installs the languages that you select here", StringComparison.Ordinal));
        Assert.DoesNotContain(reader, p => p.Text.Contains("checked here", StringComparison.Ordinal));
        Assert.Contains(json, p => p.Path.Contains("MaintenanceWindows", StringComparison.Ordinal));
        Assert.Contains(json, p => p.Path.Contains("Collections", StringComparison.Ordinal));
        Assert.Contains(json, p => p.Path.Contains("Catalog", StringComparison.Ordinal));
        // Each CMPivot query of the program is one text of the scan.
        var queries = Directory.GetFiles(Path.Combine(Root(), "src"), "*.cmpivot", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                           && !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(queries);
        Assert.Equal(queries.Count, all.Count(p => p.Path.EndsWith(".cmpivot", StringComparison.Ordinal)));
    }

    // ----------------------------------------------------------------------------------------------------------------- F9

    [Fact]
    public void NoFixtureOfATestTellsTheReaderToCheckABox()
    {
        // A test that renders a window with fixture text shows that text in a capture of the window. The files of the tooltip tests hold the banned words as data.
        var dataFiles = new[] { "TooltipReview6Tests.cs", "TooltipReview7Tests.cs", "TooltipReview8Tests.cs", "TooltipReview9Tests.cs", "TooltipReview10Tests.cs", "TooltipReview11Tests.cs", "TooltipReview12Tests.cs", "TooltipRuleTests.cs", "TooltipScanner.cs", "TooltipTextReachTests.cs", "ProgramTexts.cs" };
        var imperative = TooltipReview6Tests.CheckBoxWords.Skip(6).ToArray();
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "tests"), "*.cs", SearchOption.AllDirectories))
        {
            if (dataFiles.Contains(Path.GetFileName(file)) || file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            foreach (var piece in ProgramTexts.InCSharp(Path.GetRelativePath(Root(), file), File.ReadAllText(file)))
                bad.AddRange(imperative.SelectMany(rx => piece.Find(rx)));
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        Assert.Contains("Select the collections", Read("tests/ApplicationPackagerEngine.Tests/Collections/CollectionCompliancePageTests.cs"));
        Assert.Contains("Select the collections", Read("tests/ApplicationPackagerEngine.Tests/WindowGridRowsMoreTests.cs"));
        Assert.Contains("Select the collections", Read("tests/ApplicationPackagerEngine.Tests/Deployments/DeploymentRingsRenderTests.cs"));
    }

    // ----------------------------------------------------------------------------------------------------------------- F10

    [Fact]
    public void OneActionHasOneSpellingInEveryMenuAndInTheDocs()
    {
        var menus = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.Menus.cs");
        var names = Regex.Matches(menus, "Item\\(\"(Import [Ff]rom URL)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, names.Count);
        Assert.All(names, n => Assert.Equal("Import From URL", n));
        Assert.DoesNotContain("Import from URL", menus);
        foreach (var doc in new[] { "docs/core/packages.md", "docs/core/import-vendor-definitions.md" })
            Assert.DoesNotContain("Import from URL", Read(doc));
        Assert.Contains("**Import From URL**", Read("docs/core/import-vendor-definitions.md"));
    }
}
