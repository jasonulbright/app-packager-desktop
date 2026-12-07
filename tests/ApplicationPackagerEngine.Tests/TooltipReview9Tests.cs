using System.Xml.Linq;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 9 (G1 to G7). G1: the check box column of the Settings grid and the scanner rule for check box columns. G2: "checked or not" in a doc. G3: the exceptions
/// of the Workbench window test. G4 and G5: the reader of JSON texts. G6: the SID of the capture account in the guide images. G7 is pinned in LabSuiteFreshBuildTests.
/// </summary>
public class TooltipReview9Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static XDocument Xaml(string body) => XDocument.Parse($"<Grid {Ns}>{body}</Grid>", LoadOptions.SetLineInfo);

    // ----------------------------------------------------------------------------------------------------------------- G1

    [Fact]
    public void TheCheckBoxColumnOfTheApplicationsGridIsCalledSelectAndItsBoxSaysSelect()
    {
        var page = XDocument.Load(Path.Combine(TooltipScanner.UiRoot(), "Views", "Pages", "SettingsPage.xaml"), LoadOptions.SetLineInfo);
        var column = page.Descendants().Single(e => e.Name.LocalName == "DataGridTemplateColumn"
            && e.Descendants().Any(d => d.Name.LocalName == "CheckBox" && d.Attributes().Any(a => a.Value.Contains("IsSelected", StringComparison.Ordinal))));
        Assert.Equal("Select", (string?)column.Attribute("Header"));
        var box = column.Descendants().Single(d => d.Name.LocalName == "CheckBox");
        Assert.Equal("Select application", box.Attributes().Single(a => a.Name.LocalName == "AutomationProperties.Name").Value);
        Assert.Equal("Selects this application. The buttons above then change it.", (string?)box.Attribute("ToolTip"));
        // The page of the docs names the column the same way.
        var doc = Read("docs/core/settings-page.md");
        Assert.Contains("| **Select** | Selected or not | Selects the application for **Bulk edit**. |", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("| **Check** | Selected or not", doc, StringComparison.Ordinal);
    }

    [Fact]
    public void NoCheckBoxOrCheckBoxColumnOfTheUiUsesTheVerbCheckOrMarks() =>
        Assert.True(!TooltipScanner.CheckBoxColumnProblems(TooltipScanner.UiRoot()).Any(), string.Join(Environment.NewLine, TooltipScanner.CheckBoxColumnProblems(TooltipScanner.UiRoot())));

    [Theory]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridTemplateColumn Header=\"Check\"><DataGridTemplateColumn.CellTemplate><DataTemplate><CheckBox IsChecked=\"{Binding On}\" /></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn></DataGrid.Columns></DataGrid>", "header of a check box column")]
    [InlineData("<DataGridCheckBoxColumn Header=\"Check\" Binding=\"{Binding On}\" />", "header of a check box column")]
    [InlineData("<CheckBox AutomationProperties.Name=\"Check\" IsChecked=\"{Binding On}\" />", "accessible name")]
    [InlineData("<CheckBox AutomationProperties.Name=\"Select application\" ToolTip=\"Marks this application.\" />", "starts with 'Marks'")]
    public void TheRuleRefusesTheVerbCheckOrMarksOnACheckBoxColumn(string body, string reason) =>
        Assert.Contains(TooltipScanner.CheckBoxColumnProblems("a.xaml", Xaml(body)), p => p.Contains(reason, StringComparison.Ordinal));

    [Fact]
    public void TheRuleLeavesAValidationColumnAndACheckForAnUpdateAlone()
    {
        var body = "<DataGrid><DataGrid.Columns><DataGridTextColumn Header=\"Check\" Binding=\"{Binding Label}\" />"
            + "<DataGridTemplateColumn Header=\"Check\"><DataGridTemplateColumn.CellTemplate><DataTemplate><TextBlock Text=\"{Binding Outcome}\" /></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn>"
            + "</DataGrid.Columns></DataGrid><CheckBox Content=\"Check for a new version when the app starts\" AutomationProperties.Name=\"Check for a new version\" ToolTip=\"Selects whether the app looks for a newer release.\" />"
            + "<CheckBox AutomationProperties.Name=\"Select application\" ToolTip=\"Selects this application.\" />";
        Assert.Empty(TooltipScanner.CheckBoxColumnProblems("a.xaml", Xaml(body)));
    }

    // ----------------------------------------------------------------------------------------------------------------- G2

    [Fact]
    public void TheDefinitionFormatDocSaysSelectedOrNotForTheChoicesOfALocaleList()
    {
        var doc = Read("docs/reference/definition-format-sections.md");
        Assert.Contains("A code that every non-empty choice carries, selected or not.", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("checked or not", doc, StringComparison.OrdinalIgnoreCase);
        // The class: the pattern list knows the phrase and its forms.
        Assert.Contains(TooltipReview6Tests.CheckBoxWords, rx => rx.IsMatch("carries, checked or not."));
        Assert.Contains(TooltipReview6Tests.CheckBoxWords, rx => rx.IsMatch("Shows each box, Checked Or Cleared."));
    }

    // ----------------------------------------------------------------------------------------------------------------- G3

    [Fact]
    public async Task OnlyTheStopOfTheLoadOfTheApplicationsIsAnAcceptedExceptionOfTheWindowTest()
    {
        // The real stop: the load reads the settings of a window model that has no settings service.
        var viewModel = new WorkbenchWindowViewModel(null!, null!, null!, null!);
        var stop = await Assert.ThrowsAsync<NullReferenceException>(() => viewModel.InitializeAsync());
        Assert.True(TooltipReview7WindowTests.IsTheStopOfTheLoad(stop), stop.ToString());
        // Another exception type, and the same type from another place, are failures of the window.
        Assert.False(TooltipReview7WindowTests.IsTheStopOfTheLoad(new InvalidOperationException("layout")));
        Assert.False(TooltipReview7WindowTests.IsTheStopOfTheLoad(OtherNullReference()));
        Assert.False(TooltipReview7WindowTests.IsTheStopOfTheLoad(new NullReferenceException("never thrown, no stack")));
    }

    private static NullReferenceException OtherNullReference()
    {
        try { string? none = null; _ = none!.Length; }
        catch (NullReferenceException e) { return e; }
        throw new InvalidOperationException("unreachable");
    }

    [Fact]
    public void TheWindowTestKeepsEveryExceptionOfTheWindow()
    {
        var text = Read("tests/ApplicationPackagerEngine.Tests/TooltipReview7Tests.cs");
        Assert.Contains("stops.Add(e.Exception)", text, StringComparison.Ordinal);
        Assert.Contains("Assert.All(stops", text, StringComparison.Ordinal);
        Assert.DoesNotContain("loadStopped", text, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- G4

    [Fact]
    public void TheReaderOfJsonGivesTheLineOfEachValueAlsoWhenAValueRepeats()
    {
        var json = "{\n  \"Items\": [\n    { \"Label\": \"Languages\" },\n    { \"Label\": \"Languages\" },\n    { \"Label\": \"Languages\", \"Tooltip\": \"Say \\\"Tick\\\" here.\" }\n  ],\n  \"Description\": \"Languages\"\n}";
        var pieces = ProgramTexts.InJson("d.json", json).ToList();
        Assert.Equal(["Languages", "Languages", "Languages", "Say \"Tick\" here.", "Languages"], pieces.Select(p => p.Text).ToList());
        Assert.Equal([3, 4, 5, 5, 7], pieces.Select(p => p.Line).ToList());
        // A value of more than 24 characters that another value starts with.
        var longer = "{\n \"Note\": \"Installs the languages that you select here\",\n \"Description\": \"Installs the languages that you select here, and more.\"\n}";
        Assert.Equal([2, 3], ProgramTexts.InJson("d.json", longer).Select(p => p.Line).ToList());
    }

    // ----------------------------------------------------------------------------------------------------------------- G5

    [Fact]
    public void TheKeyNameIsATextOnlyInTheTemplates()
    {
        // In a catalog entry and in a definition, "Name" names a parameter or a value, so a banned word there is no text of the program.
        var parameters = "{ \"Label\": \"Shown\", \"Parameters\": [ { \"Name\": \"Tick\" }, { \"Name\": \"SiteServer\" } ] }";
        Assert.Equal(["Shown"], ProgramTexts.InJson("src/X/Catalog/Entries/a.json", parameters).Select(p => p.Text).ToList());
        Assert.Equal(["Shown"], ProgramTexts.InJson(@"src\X\Definitions\a.json", parameters).Select(p => p.Text).ToList());
        // In a template the name is shown to the user.
        var template = "{ \"Name\": \"Workstations | Windows 11\" }";
        Assert.Equal(["Workstations | Windows 11"], ProgramTexts.InJson("src/X/Collections/Templates/a.json", template).Select(p => p.Text).ToList());
        Assert.Equal(["Workstations | Windows 11"], ProgramTexts.InJson(@"src\X\MaintenanceWindows\Templates\a.json", template).Select(p => p.Text).ToList());
    }

    [Fact]
    public void TheScanOfTheProgramReadsNoParameterNameOfTheCatalogAsText()
    {
        var json = ProgramTexts.All(Root(), scripts: false).Where(p => p.Path.EndsWith(".json", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(json, p => p.Path.Replace('\\', '/').Contains("/Entries/", StringComparison.Ordinal) && p.Text is "SiteServer" or "SiteCode");
        Assert.Contains(json, p => p.Path.Replace('\\', '/').Contains("/Templates/", StringComparison.Ordinal) && p.Text.StartsWith("Workstations", StringComparison.Ordinal));
    }

    // ----------------------------------------------------------------------------------------------------------------- G6

    [Fact]
    public void TheCaptureSendsTheAuditLogOfTheDeploymentHelperToAFolderOfTheRunWithNoSid()
    {
        var lib = Read("tools/guide-capture/GuideLib.ps1");
        Assert.Contains("AuditLogPath = (Join-Path $script:GuideRun", lib, StringComparison.Ordinal);
        var runbook = Read("tools/guide-capture/RUNBOOK.md");
        Assert.Contains("Find-ImageIdentifiers.ps1", runbook, StringComparison.Ordinal);
        Assert.Contains("-Owner guide", runbook, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Root(), "tools", "guide-capture", "Find-ImageIdentifiers.ps1")));
    }
}
