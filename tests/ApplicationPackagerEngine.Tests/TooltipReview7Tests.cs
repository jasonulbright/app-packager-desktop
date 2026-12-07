using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.ViewModels.Pages;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Pages;
using ApplicationPackagerUI.Views.Windows;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 7. Each test pins one finding (N1 to N14). The tests that read source text only pin the wording; the tests of
/// <see cref="TooltipReview7WindowTests"/> run the page or the window, so a line that is bound but not visible is caught.
/// </summary>
public class TooltipReview7Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>The element with the x:Name, from its tag to the end of the tag.</summary>
    private static string Element(string xaml, string name)
    {
        var start = xaml.IndexOf("x:Name=\"" + name + "\"", StringComparison.Ordinal);
        Assert.True(start >= 0, name);
        var open = xaml.LastIndexOf('<', start);
        var end = xaml.IndexOf("/>", start, StringComparison.Ordinal);
        return xaml[open..(end + 2)];
    }

    // ----------------------------------------------------------------------------------------------------------------- N1, N2, N14

    [Fact]
    public void TheBlockedLineOfThePackagesPageHasNoTipThatRepeatsItsText()
    {
        var packages = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.xaml");
        var line = Element(packages, "txtPublishBlocked");
        Assert.DoesNotContain("ToolTip", line);
        // Collapsed, it takes no room: the line is docked in the bar, and the bar has no fixed height.
        Assert.Contains("HasPublishBlockedText", line);
        Assert.DoesNotContain("the count of the checked applications", packages);
    }

    [Fact]
    public void TheBlockedLineOfTheWorkbenchWrapsAtTheWidthOfTheBodyAndHasNoTip()
    {
        var workbench = Read("src/ApplicationPackagerUI/Views/Windows/WorkbenchWindow.xaml");
        var line = Element(workbench, "txtPublishBlocked");
        Assert.Contains("TextWrapping=\"Wrap\"", line);
        Assert.DoesNotContain("TextTrimming", line);
        Assert.DoesNotContain("MaxWidth", line);
        Assert.DoesNotContain("ToolTip", line);
        Assert.Contains("DockPanel.Dock=\"Bottom\"", line);
        // The footer holds the buttons only: no second text there.
        var footer = workbench[workbench.IndexOf("<mk:DialogFrame.FootRight>", StringComparison.Ordinal)..];
        Assert.DoesNotContain("txtPublishBlocked", footer);
    }

    // ----------------------------------------------------------------------------------------------------------------- N3

    private static IEnumerable<(string Id, string Tip, bool Enabled)> Entries(ContextMenu menu) =>
        menu.Items.OfType<MenuItem>().Select(i => (AutomationProperties.GetAutomationId(i), Convert.ToString(i.ToolTip) ?? "", i.IsEnabled));

    [Fact]
    public void EveryActionOfTheRowMenuThatIsOffSaysWhatItNeeds() => StaTestHelper.Run(() =>
    {
        var menu = new ContextMenu();
        RowActions.Fill(menu, null, (_, _) => { }, _ => [], _ => { });
        var items = Entries(menu).ToList();
        Assert.Equal(RowActions.All.Count, items.Count);
        Assert.All(items, i => { Assert.False(i.Enabled); Assert.StartsWith("Needs an application.", i.Tip); });

        // An application without a CPE: the two CVE source actions are off and say why; the others keep what they do.
        var row = new PackagerInfo { Uid = "a", Application = "Alpha" };
        RowActions.Fill(menu, row, (_, _) => { }, _ => [], _ => { });
        var withoutCpe = Entries(menu).ToDictionary(i => i.Id);
        foreach (var id in new[] { "miRowOpenCveSources", "miRowCopyCveIds" })
        {
            Assert.False(withoutCpe[id].Enabled);
            Assert.StartsWith("Needs a CPE.", withoutCpe[id].Tip);
        }
        Assert.All(withoutCpe.Where(p => p.Value.Enabled), p => Assert.DoesNotContain("Needs", p.Value.Tip));
    });

    [Fact]
    public void ThePageMenusGiveTheNeedOfEveryItemThatTheStateTurnsOff()
    {
        var menus = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.Menus.cs");
        // Each item that is off without a selection or a row names it; each item that a run turns off names the run.
        Assert.Contains("HistoryRow() is null ? \"Needs an application.", menus);
        Assert.Contains("GetSelectedPackager() is null ? \"Needs a selected row.", menus);
        Assert.Contains("vm.HasSelection ? \"Shows only the selected applications", menus);
        Assert.Contains("vm.HasSelection ? \"Clears the selection of every application", menus);
        Assert.Matches(@"miImportFromUrl""[^;]*vm\.IsOperationRunning \? PackagesViewModel\.OperationRunningTip", Regex.Replace(menus, @"\s+", " "));
        Assert.Contains("Needs a selected application.", menus);
        var page = Read("src/ApplicationPackagerUI/Views/Pages/PackagesPage.xaml.cs");
        Assert.Contains("row is null ? \"Needs a selected row.", page);
        Assert.DoesNotContain("\"Open the details of the application", page);
        var docs = Read("docs/core/packages.md");
        Assert.DoesNotContain("Unchecks every row", docs);
        Assert.Contains("Clears the selection of every application", docs);
    }

    // ----------------------------------------------------------------------------------------------------------------- N4

    [Fact]
    public void TheSupersedenceWarningNamesConfigMgrAsTheOnlyRuleAndSaysIntuneIsNotProven()
    {
        var settings = Read("src/ApplicationPackagerUI/Views/Pages/SettingsPage.xaml");
        Assert.Contains("Replace and uninstall needs Exact in ConfigMgr.", settings);
        Assert.Contains("Intune supersedence is not proven against a tenant.", settings);
        Assert.DoesNotContain("Replace and uninstall requires Exact.", settings);
        Assert.DoesNotContain("Intune uses the same mode.", settings);
        Assert.Contains("ToolTip=\"The mode Replace and uninstall needs Exact in ConfigMgr. Intune uses this mode without that rule. Intune supersedence is not proven against a tenant.\"", settings);
        Assert.Contains("Replace and uninstall needs the ConfigMgr version rule Exact.\" />", settings);
        Assert.Contains("needs the ConfigMgr version rule Exact.", Read("src/ApplicationPackagerUI/Services/ApplicationColumns.cs"));
        Assert.Contains("not proven against a tenant", Read("docs/core/settings-page.md"));
        Assert.Contains("a ConfigMgr publish with **Minimum** and this mode is refused", Read("docs/core/settings-page.md"));
    }

    // ----------------------------------------------------------------------------------------------------------------- N5

    [Fact]
    public void TheConnectionFailureTextOfTheDocsIsTheTextTheProgramWrites()
    {
        // The program writes "Could not connect to site {SiteCode}. {reason}" and the reason is a sentence of SiteQueryFailure.Words.
        Assert.Contains("$\"Could not connect to site {settings.SiteCode}. {SiteQueryFailure.Safe(failure)}\"", Read("src/ApplicationPackagerUI/ViewModels/Pages/PackagesViewModel.cs"));
        foreach (var doc in new[] { "docs/core/packages.md", "docs/getting-started.md", "docs/reference/error-messages.md", "docs/troubleshooting.md" })
        {
            var text = Read(doc);
            Assert.DoesNotContain("ensure the Configuration Manager console is available", text);
            Assert.DoesNotContain("Check Settings and ensure", text);
            Assert.Contains("Could not connect to site", text);
        }
        var packages = Read("docs/core/packages.md");
        foreach (var code in new[] { "ERROR:CM_CMDLETS_NOT_AVAILABLE", "ERROR:SITE_DRIVE_FAILED", "ERROR:SITE_CODE_MISMATCH", "ERROR:QUERY_FAILED" })
            Assert.Contains(SiteQueryFailure.Words(code), packages);
    }

    [Fact]
    public void EveryScriptOfTheProgramNamesTheConsoleLikeTheTextsOfTheProgram()
    {
        // The catalog scripts throw their text to the user. Each throw about the console says Configuration Manager console, like every text of the program (LX-014).
        var scripts = ProgramTexts.SourceFiles(Root(), ".ps1").ToList();
        Assert.True(scripts.Count >= 16);
        var consoleThrows = scripts.Where(f => File.ReadAllText(f).Contains("console installed", StringComparison.Ordinal)).ToList();
        Assert.True(consoleThrows.Count >= 16, "The catalog scripts that need the console: " + consoleThrows.Count);
        Assert.All(consoleThrows, f => Assert.Contains("Run this from a computer with the Configuration Manager console installed.", File.ReadAllText(f)));
        Assert.DoesNotContain(scripts, f => File.ReadAllText(f).Contains("ConfigMgr console", StringComparison.Ordinal));
    }

    // ----------------------------------------------------------------------------------------------------------------- N6, N7

    [Fact]
    public void AValidatedPatternIsNotSelected()
    {
        var text = Read("docs/reference/definition-format-sections.md");
        Assert.DoesNotContain("the pattern is selected", text);
        Assert.Contains("the pattern is validated", text);
    }

    [Fact]
    public void EveryButtonThatSelectsWhatAFilterShowsUsesTheVerbSelect()
    {
        var root = Path.Combine(Root(), "src", "ApplicationPackagerUI");
        var xamlFiles = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)).ToList();
        var all = string.Join("\n", xamlFiles.Select(File.ReadAllText));
        Assert.DoesNotMatch(@"Content=""Check (?:shown|all|none)""", all);
        Assert.DoesNotMatch(@"ToolTip=""Checks every", all);
        var bad = new List<string>();
        foreach (var file in xamlFiles)
            foreach (Match button in Regex.Matches(File.ReadAllText(file), @"<(?:ui:)?Button\b[^>]*Content=""Select (?:shown|all)""[^>]*>", RegexOptions.Singleline))
                if (!Regex.IsMatch(button.Value, @"ToolTip=""Selects every ")) bad.Add(Path.GetFileName(file) + ": " + button.Value[..Math.Min(90, button.Value.Length)]);
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        foreach (var name in new[] { "CollectionPickerWindow", "MaintenanceApplyTemplateWindow", "DpContentPairsWindow", "HygieneFindingsPickerWindow", "RingCollectionPickerWindow" })
            Assert.Contains("Content=\"Select shown\"", Read($"src/ApplicationPackagerUI/Views/Windows/{name}.xaml"));
    }

    [Fact]
    public void TheDocsNameTheButtonsThatTheProgramShows()
    {
        foreach (var doc in new[] { "docs/tools/dp-content-manager.md", "docs/tools/maintenance-windows.md", "docs/tools/site-hygiene.md", "docs/tools/collection-and-compliance.md" })
        {
            var text = Read(doc);
            Assert.DoesNotContain("Check shown", text);
            Assert.Contains("Select shown", text);
        }
        Assert.DoesNotContain("**Check all**", Read("docs/core/settings-page.md"));
        Assert.Contains("distribute to selected groups when deploying", Read("docs/tools/deployment-helper.md"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Distribute to selected groups when deploying", Read("src/ApplicationPackagerUI/Views/Pages/DeploymentHelperPage.xaml"));
    }

    // ----------------------------------------------------------------------------------------------------------------- N9, N10: the reader of the texts

    private static List<string> Strings(string source) => ProgramTexts.InCSharp("a.cs", source).Select(p => p.Text).ToList();

    [Fact]
    public void TheReaderFindsARawStringAndAMultiLineVerbatimStringAndAnInterpolatedHole()
    {
        var raw = "var a = \"\"\"\n    Needs the Configuration Manager\n    console on this computer.\n    \"\"\";";
        Assert.Contains(Strings(raw), s => Regex.IsMatch(s, @"Configuration Manager\s+console"));
        var verbatim = "var b = @\"Needs the Configuration Manager\r\nconsole\" + \"x\";";
        Assert.Contains(Strings(verbatim), s => Regex.IsMatch(s, @"Configuration Manager\s+console"));
        var interpolated = "var c = $\"A {(x ? \"Tick\" : \"y\")} text {{kept}}\";";
        var found = Strings(interpolated);
        Assert.Contains("Tick", found);
        Assert.Contains(found, s => s.Contains("A ", StringComparison.Ordinal) && s.Contains("text {kept}", StringComparison.Ordinal));
        // A comment is no text; a char literal of a quote does not open a string.
        Assert.Empty(Strings("// \"Tick\"\n/* \"Tick\" */ var q = '\"';"));
        Assert.Equal(["after"], Strings("var d = \"\"; var e = \"after\";"));
    }

    [Fact]
    public void TheReaderFindsTheLineOfATextAndKeepsTheLiteralTick()
    {
        var pieces = ProgramTexts.InCSharp("a.cs", "var a = 1;\nvar b = \"Tick\";\nvar c = \"\"\"\n  one\n  Ticks\n  \"\"\";").ToList();
        Assert.Equal(2, pieces.Count);
        var tick = TooltipReview6Tests.CheckBoxWords[0];
        Assert.Equal(["a.cs:2: Tick"], pieces[0].Find(tick));
        Assert.Single(pieces[1].Find(tick));
        Assert.Equal(5, int.Parse(pieces[1].Find(tick).Single().Split(':')[1]));
        // A name in code is no text: .Ticks and Unchecked= are not read.
        Assert.Empty(Strings("var t = x.Ticks; var u = unchecked(1);"));
        var xaml = ProgramTexts.InXaml("a.xaml", "<Path xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Name=\"Tick\" Unchecked=\"Box_Unchecked\" ToolTip=\"Shows the tick.\"><!-- Tick --></Path>").ToList();
        Assert.Equal(["Box_Unchecked", "Shows the tick."], xaml.Select(p => p.Text).ToList());
        Assert.Single(xaml.SelectMany(p => p.Find(tick)));
    }
}

/// <summary>Q-222, delta review 7 (N2, N3, N11). The page and the window run: a line that is bound but not shown, or a menu item that is off with no cause, fails here.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TooltipReview7WindowTests
{
    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(target, value);

    private static PackagesViewModel NewViewModel()
    {
        var viewModel = (PackagesViewModel)RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
        var row = new PackagerInfo { Uid = "a", Application = "Alpha", Vendor = "Contoso", Status = "Ready" };
        viewModel.Packagers = [row];
        viewModel.FilteredPackagers = [row];
        return viewModel;
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void ThePackagesPageShowsTheBlockedLineWhenItHasATextAndGivesTheRoomBackWhenItDoesNot(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            System.Windows.Application.Current.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
            var viewModel = NewViewModel();
            var reason = "Review publish is not ready. ConfigMgr: The Configuration Manager console is required. It is not detected on this workstation. Intune: Publish requires Intune credentials.";
            viewModel.PublishBlockedText = reason;
            var page = new PackagesPage(viewModel);
            var window = new Window { Width = 1500, Height = 800, WindowStyle = WindowStyle.None, Content = page };
            Show(window);
            try
            {
                Settle(window);
                var line = ById<TextBlock>(page, "txtPublishBlocked");
                var bar = ById<FrameworkElement>(page, "pnlBatchBar");
                Assert.True(line.IsVisible, "The text is bound, so the line shows.");
                Assert.Equal(reason, line.Text);
                Assert.Null(line.ToolTip);
                Assert.True(line.ActualHeight >= line.FontSize, "The line has no height.");
                var withLine = bar.ActualHeight;

                viewModel.PublishBlockedText = "";
                Settle(window);
                Assert.False(line.IsVisible);
                Assert.Equal(Visibility.Collapsed, line.Visibility);
                Assert.Equal(0, line.ActualHeight);
                Assert.True(withLine - bar.ActualHeight >= line.FontSize, "A hidden line takes no room: the bar keeps its height.");
            }
            finally { window.Close(); }
        });
    }

    /// <summary>The one exception that the render of the Workbench window in a test may raise: the load of the applications reads the settings, and the test has no settings service. The throw site (the first frame of the stack) must be the load itself: a null reference in code that the load calls is a failure.</summary>
    internal static bool IsTheStopOfTheLoad(Exception e) =>
        e is NullReferenceException && e.StackTrace?.TrimStart().Split('\n')[0].Contains("WorkbenchWindowViewModel.InitializeAsync", StringComparison.Ordinal) == true;

    [Theory]
    [InlineData(ApplicationTheme.Light, 1370, 730)]
    [InlineData(ApplicationTheme.Dark, 1370, 730)]
    [InlineData(ApplicationTheme.Light, 1024, 700)]
    [InlineData(ApplicationTheme.Dark, 1024, 700)]
    public void TheWorkbenchShowsTheWholeReasonOfABlockedReviewPublishAtTheWidthOfTheBody(ApplicationTheme theme, int width, int height)
    {
        WithApplication(theme, () =>
        {
            var viewModel = new WorkbenchWindowViewModel(null!, null!, null!, null!) { SiteLine = "Site MCM" };
            // The real constructor runs: DataContext, InitializeComponent, the frame of the dialogs and the handlers. When the window is rendered it starts the load of the applications,
            // and that reads the settings of the user. The test has no settings service (as WorkbenchPublishAllTests has none), so the load stops at its first line and changes nothing;
            // the dispatcher of the window gets that exception, and the test takes it. The test keeps every exception, not the last one, and each must be that stop
            // (IsTheStopOfTheLoad): any other failure of the window during the render fails the test.
            var window = new WorkbenchWindow(viewModel) { Width = width, Height = height };
            var stops = new List<Exception>();
            window.Dispatcher.UnhandledException += (_, e) => { stops.Add(e.Exception); e.Handled = true; };
            var host = window;
            Assert.Same(viewModel, window.DataContext);
            Show(host);
            try
            {
                Settle(host);
                var line = (TextBlock)window.FindName("txtPublishBlocked");
                Assert.False(line.IsVisible, "The line shows only with a text.");

                var readiness = new PublishReadiness(new SystemsInUse { ConfigMgr = true, Intune = true, Wsus = true }, false, "", @"\\cm01\share", "", "", false, "");
                viewModel.ApplyPublishState(readiness);
                Settle(host);
                var reason = PublishAllState.BlockedLine(readiness)!;
                Assert.Equal(reason, line.Text);
                Assert.True(line.IsVisible);
                Assert.True(reason.Length > 150, "The test needs a long reason.");

                // The whole reason shows: the line wraps, never trims, and is as high as the text needs at its width.
                Assert.Equal(TextWrapping.Wrap, line.TextWrapping);
                Assert.Equal(TextTrimming.None, line.TextTrimming);
                var formatted = new FormattedText(reason, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                    new Typeface(line.FontFamily, line.FontStyle, line.FontWeight, line.FontStretch), line.FontSize, System.Windows.Media.Brushes.Black, VisualTreeHelper.GetDpi(line).PixelsPerDip)
                { MaxTextWidth = line.ActualWidth };
                Assert.True(line.ActualHeight >= formatted.Height - 1, $"{theme} {width}: the line is {line.ActualHeight} high and the text needs {formatted.Height}.");
                var body = (FrameworkElement)window.FindName("gridBody");
                Assert.True(line.ActualWidth >= body.ActualWidth - 1, "The line has the width of the body.");

                // It takes its room from the editor: it ends above the footer, the buttons stay inside the window, and the editor keeps a height.
                var publish = (FrameworkElement)window.FindName("btnPublishAll");
                Assert.True(Origin(line, host).Y + line.ActualHeight <= Origin(publish, host).Y + 1, "The line overlaps the footer.");
                AssertInside(host, publish, host.ActualHeight, "btnPublishAll");
                Assert.True(Origin(publish, host).X + publish.ActualWidth <= host.ActualWidth, "Review publish is out of the window.");
                Assert.True(body.ActualHeight > 100, "The editor has no room.");

                viewModel.ApplyPublishState(new PublishReadiness(new SystemsInUse { ConfigMgr = true }, true, "MCM", @"\\cm01\share", "", "", false, ""));
                Settle(host);
                Assert.False(line.IsVisible);
            }
            finally { host.Close(); }
            Assert.All(stops, e => Assert.True(IsTheStopOfTheLoad(e), "The window failed in another way than the stop of the load of the applications: " + e));
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void EveryItemOfThePageMenusThatIsOffGivesItsNeedOrItsCause(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            System.Windows.Application.Current.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();

            // No selection and no checklist: Show details, Show selected applications, Clear selection, Operation history and the checklist are off and say what they need.
            var viewModel = NewViewModel();
            var page = new PackagesPage(viewModel);
            var more = page.BuildMoreMenu().Items.OfType<MenuItem>().ToList();
            var off = more.Where(i => !i.IsEnabled).ToList();
            Assert.Equal(["miClearSelection", "miExportCheckResults", "miOperationHistory", "miSetupChecklist", "miShowDetails", "miShowSelected"],
                off.Select(AutomationProperties.GetAutomationId).OrderBy(x => x, StringComparer.Ordinal).ToList());
            foreach (var item in off)
                Assert.True(Convert.ToString(item.ToolTip)!.StartsWith("Needs ", StringComparison.Ordinal), AutomationProperties.GetAutomationId(item) + ": " + item.ToolTip);
            Assert.Equal("Needs a selected application. Select the check box of an application first.", more.Single(i => AutomationProperties.GetAutomationId(i) == "miClearSelection").ToolTip);
            Assert.Equal("Needs a selected row. Select a row in the grid.", more.Single(i => AutomationProperties.GetAutomationId(i) == "miShowDetails").ToolTip);

            // A run: the commands that a run turns off give the running tip, in the More menu and in Add or import.
            var running = NewViewModel();
            SetField(running, "_isOperationRunning", true);
            var off1 = new RelayCommand(() => { }, () => false);
            typeof(PackagesViewModel).GetField("<ImportFromUrlCommand>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(running, off1);
            typeof(PackagesViewModel).GetField("<CveReportCommand>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(running, off1);
            var runningPage = new PackagesPage(running);
            var addOrImport = runningPage.BuildAddOrImportMenu().Items.OfType<MenuItem>().ToList();
            var import = addOrImport.Single(i => AutomationProperties.GetAutomationId(i) == "miImportFromUrl");
            Assert.False(import.IsEnabled);
            Assert.Equal(PackagesViewModel.OperationRunningTip, import.ToolTip);
            foreach (var item in addOrImport.Where(i => !i.IsEnabled))
                Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(item.ToolTip)), AutomationProperties.GetAutomationId(item));
            var moreRunning = runningPage.BuildMoreMenu().Items.OfType<MenuItem>().Where(i => !i.IsEnabled && AutomationProperties.GetAutomationId(i) is "miMoreImportFromUrl" or "miCveReport").ToList();
            Assert.NotEmpty(moreRunning);
            Assert.All(moreRunning, i => Assert.Equal(PackagesViewModel.OperationRunningTip, i.ToolTip));
        });
    }
}
