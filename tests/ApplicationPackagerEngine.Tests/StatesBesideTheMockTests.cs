using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services.OneClick;
using ApplicationPackagerEngine.Services.Supersedence;
using ApplicationPackagerUI.Controls.Mock;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using DataGrid = System.Windows.Controls.DataGrid;
using DataGridRow = System.Windows.Controls.DataGridRow;
using MenuItem = System.Windows.Controls.MenuItem;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The states that no mock draws of the One Click plan, the results and the review: every extra line of the plan at once, long messages in a
/// results table, what the row menu has, and the Intune review.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class StatesBesideTheMockTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("apd-states-").FullName;

    public void Dispose() => TestCleanup.DeleteDirectory(_folder);

    private sealed class NoRunner : IOneClickRunner
    {
        public Task<bool> RunAsync(IReadOnlyList<OneClickPlanItem> rows, OneClickRunOptions options, CancellationToken ct) => Task.FromResult(false);
    }

    private static List<PackagerInfo> Rows(int count) =>
        Enumerable.Range(0, count).Select(i => new PackagerInfo { Uid = "a" + i, Application = $"App {i:00}", IsJsonDefined = true }).ToList();

    private OneClickPlanViewModel Plan(List<PackagerInfo> rows, Func<OneClickPlanSettings>? settings = null, Func<PackagerInfo, bool>? supersedes = null,
        string action = OneClickActionNames.StageAndPackage, string onExisting = OneClickOnExisting.Overwrite, string comment = "WO-9") =>
        new(new OneClickPlanContext
        {
            Apps = rows.Select(p => (new OneClickApp(p.Uid, p.Application, "Contoso", "2.0", "1.0"), (PackagerInfo?)p)).ToList(),
            Settings = settings ?? (() => new OneClickPlanSettings
            {
                Tracked = rows.Select(p => p.Uid).ToList(),
                // WSUS is approved for a group, and Intune is not ready: the plan has a scope line and a blocking line.
                DefaultDestinations = new DestinationSet(true, true, true),
                Readiness = OneClickPlanner.Readiness(new PublishReadiness(new SystemsInUse { ConfigMgr = true, Wsus = true, Intune = true }, true, "MCM",
                    @"\\cm01\share", "", "", false, "wsus01")),
                Scope = new OneClickScopeSettings(WsusApprovalGroup: "Pilot")
            }),
            Action = action,
            OnExisting = onExisting,
            Comment = comment,
            Supersedes = supersedes ?? (_ => true),
            ReportFolder = _folder
        }, new NoRunner());

    /// <summary>A plan as the mock draws it: ConfigMgr only and ready, no comment, no overwrite and no supersedence.</summary>
    private OneClickPlanViewModel DrawnPlan(string action = OneClickActionNames.StageAndPackage)
    {
        var rows = Rows(2);
        return Plan(rows, () => new OneClickPlanSettings
        {
            Tracked = rows.Select(p => p.Uid).ToList(),
            DefaultDestinations = new DestinationSet(true, false, false),
            Readiness = OneClickPlanner.Readiness(new PublishReadiness(new SystemsInUse { ConfigMgr = true }, true, "MCM", @"\\cm01\share", "", "", false, ""))
        }, _ => false, action, OneClickOnExisting.Skip, "");
    }

    // WPF opens a tooltip on keyboard focus unless the element turns that off. The opening itself needs a key of the keyboard driver, so it is
    // checked on a real screen, not here.
    private static void AssertTooltipOfKeyboardFocus(FrameworkElement element, string text)
    {
        Assert.Contains(text, Assert.IsType<string>(element.ToolTip));
        Assert.True(element.IsEnabled && element.IsKeyboardFocused);
        Assert.Null(ToolTipService.GetShowsToolTipOnKeyboardFocus(element));
        Assert.True(ToolTipService.GetIsEnabled(element));
    }

    private static int WholeRows(DataGrid grid)
    {
        var view = Descendants(grid).OfType<ScrollContentPresenter>().First();
        return Descendants(grid).OfType<DataGridRow>().Where(r => r.IsVisible).Count(r =>
        {
            var at = r.TransformToAncestor(view).TransformBounds(new Rect(r.RenderSize));
            return at.Top >= -0.5 && at.Bottom <= view.ActualHeight + 0.5;
        });
    }

    // A width of zero keeps the size that the window opens with.
    [Theory]
    [InlineData(ApplicationTheme.Light, 0, 0)]
    [InlineData(ApplicationTheme.Dark, 0, 0)]
    [InlineData(ApplicationTheme.Light, 1100, 480)]
    [InlineData(ApplicationTheme.Dark, 1100, 480)]
    public void ThePlanWithEveryExtraLineAtOnceKeepsRowsInView(ApplicationTheme theme, int width, int height)
    {
        WithApplication(theme, () =>
        {
            var model = Plan(Rows(60));
            var window = new OneClickPlanWindow(model, _folder);
            if (width > 0)
            {
                window.Width = width;
                window.Height = height;
            }
            Show(window);
            try
            {
                Settle(window);
                model.PlanOnlyCommand.Execute(null);
                Settle(window);
                Settle(window);
                foreach (var id in new[] { "txtPlanRisk", "txtPlanBlocking", "txtPlanSummary" }) Assert.True(ById<TextBlock>(window, id).IsVisible, id);
                Assert.True(((FrameworkElement)window.FindName("txtPlanComment")).IsVisible, "The comment is not visible.");

                var grid = (DataGrid)window.FindName("gridPlan");
                var host = (Border)window.FindName("BodyHost");
                var scrolls = host.Child == window.BodyScroll;
                if (scrolls) window.BodyScroll.ScrollToEnd();
                Settle(window);
                var rows = WholeRows(grid);
                Assert.True(rows >= 3, $"{rows} whole rows show in a grid {grid.ActualHeight:0} px high.");
                var inBody = grid.TransformToAncestor(host).TransformBounds(new Rect(grid.RenderSize));
                Assert.True(inBody.Top >= -0.5 && inBody.Bottom <= host.ActualHeight + 0.5, $"The grid is at {inBody} in a body {host.ActualHeight:0} px high.");
                var foot = ById<ButtonBase>(window, "btnRun");
                AssertInside(window, foot, window.ActualHeight, "btnRun");
                Assert.True(window.ActualHeight <= Math.Max(SystemParameters.WorkArea.Height, window.MinHeight) + 0.5, $"The window is {window.ActualHeight:0} px high.");
                // The window took the room of the work area before the body scrolls.
                if (scrolls) Assert.True(window.ActualHeight >= SystemParameters.WorkArea.Height - 1, $"The body scrolls in a window {window.ActualHeight:0} px high.");
                // The whole risk text is in the layout: no scroll area of its own cuts it.
                var risk = ById<TextBlock>(window, "txtPlanRisk");
                Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(risk));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void TheRiskTextStartsWithTheScopeAndCountsALongListOfApplications()
    {
        var many = Plan(Rows(8));
        Assert.StartsWith("Scope. ", many.RiskText);
        Assert.Contains("Supersedence is on for 8 applications.", many.RiskText);
        Assert.DoesNotContain("App 07", many.RiskText);
        Assert.Contains("App 07", many.RiskDetail);

        var few = Plan(Rows(3));
        Assert.Contains("Supersedence is on for App 00, App 01, App 02.", few.RiskText);
        Assert.Null(few.RiskDetail);
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheKeyboardOpensTheNamesOfALongListOfSupersededApplications(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var window = new OneClickPlanWindow(Plan(Rows(8)), _folder);
            Show(window);
            try
            {
                Settle(window);
                var button = ById<System.Windows.Controls.Button>(window, "btnPlanSupersededNames");
                var names = ById<TextBlock>(window, "txtPlanSuperseded");
                Assert.True(button.IsVisible && button.IsTabStop && button.FocusVisualStyle is not null);
                Assert.False(names.IsVisible);
                Assert.Contains("App 07", AutomationProperties.GetHelpText(button));
                KeyPress.TabTo(window, ById<ButtonBase>(window, "btnOneClickSettings"), button);
                KeyPress.Press(System.Windows.Input.Key.Enter);
                Settle(window);
                Settle(window);
                Assert.True(names.IsVisible);
                Assert.Equal(string.Join(", ", Enumerable.Range(0, 8).Select(i => $"App {i:00}")), names.Text);
                Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(names));
                Assert.Equal("Hide the Application Names", button.Content);
                AssertInside(window, ById<ButtonBase>(window, "btnRun"), window.ActualHeight, "btnRun");
                KeyPress.Press(System.Windows.Input.Key.Enter);
                Settle(window);
                Assert.False(names.IsVisible);
            }
            finally { window.Close(); }

            var few = new OneClickPlanWindow(Plan(Rows(3)), _folder);
            Show(few);
            try
            {
                Settle(few);
                Assert.False(ById<System.Windows.Controls.Button>(few, "btnPlanSupersededNames").IsVisible);
                Assert.False(ById<TextBlock>(few, "txtPlanSuperseded").IsVisible);
            }
            finally { few.Close(); }
        });
    }

    [Fact]
    public void TheSavedActionShowsAsTextOutsideThePlansThatTheMockDraws()
    {
        foreach (var action in new[] { OneClickActionNames.StageAndPackage, OneClickActionNames.Report })
        {
            var drawn = DrawnPlan(action);
            Assert.Equal(("", "", ""), (drawn.RiskText, drawn.BlockingText, drawn.SavedActionNote));
            Assert.Contains("Existing ConfigMgr application: skip.", drawn.ActionToolTip);
        }

        var changed = new List<string?>();
        var planned = DrawnPlan();
        planned.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        planned.PlanOnlyCommand.Execute(null);
        Assert.Contains(nameof(OneClickPlanViewModel.SavedActionNote), changed);
        Assert.StartsWith("Action: check, stage and publish. Existing ConfigMgr application: skip.", planned.SavedActionNote);

        Assert.StartsWith("Action: check and stage.", DrawnPlan(OneClickActionNames.Stage).SavedActionNote);
        var risky = Plan(Rows(2));
        Assert.StartsWith("Action: check, stage and publish. Existing ConfigMgr application: overwrite.", risky.SavedActionNote);
        // The risk text has the scope, so the line does not say it again.
        Assert.Contains(risky.ScopeText, risky.RiskText);
        Assert.DoesNotContain(risky.ScopeText, risky.SavedActionNote);
    }

    [Fact]
    public void TheKeyboardReadsTheSavedActionOfADrawnPlanFromTheActionList()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = new OneClickPlanWindow(DrawnPlan(), _folder);
            Show(window);
            try
            {
                Settle(window);
                Assert.False(ById<TextBlock>(window, "txtPlanSavedAction").IsVisible);
                var list = (System.Windows.Controls.ComboBox)window.FindName("cboPlanAction");
                Assert.NotNull(list.FocusVisualStyle);
                Assert.Contains("Existing ConfigMgr application: skip.", AutomationProperties.GetHelpText(list));
                KeyPress.TabTo(window, ById<ButtonBase>(window, "btnOneClickSettings"), list);
                AssertTooltipOfKeyboardFocus(list, "Existing ConfigMgr application: skip.");
            }
            finally { window.Close(); }

            var other = new OneClickPlanWindow(Plan(Rows(2)), _folder);
            Show(other);
            try
            {
                Settle(other);
                var note = ById<TextBlock>(other, "txtPlanSavedAction");
                Assert.True(note.IsVisible);
                Assert.Contains("Existing ConfigMgr application: overwrite.", note.Text);
            }
            finally { other.Close(); }
        });
    }

    [Fact]
    public void ThePlanNoteShowsAsTextOutsideTheReviewsThatTheMockDraws()
    {
        PublishReviewViewModel Model(bool configMgr, bool intune, bool wsus, string comment = "") => new(ReviewPlan(configMgr, intune, wsus), comment);
        foreach (var drawn in new[] { Model(true, false, false), Model(true, true, true) })
        {
            Assert.Equal("", drawn.ShownPlanNote);
            Assert.Contains(drawn.PlanNoteText, drawn.ConfirmToolTip);
        }
        foreach (var other in new[] { Model(true, false, false, "WO-1"), Model(true, true, false), Model(false, true, false), Model(false, false, true) })
        {
            Assert.StartsWith("Planned from the last check.", other.ShownPlanNote);
            Assert.Contains("again when you confirm", other.ShownPlanNote);
        }
        var changed = new PublishReviewViewModel(ReviewPlan(true, false, false), "", new Dictionary<string, string> { ["u1"] = "App1 changed." });
        Assert.Equal(changed.PlanNoteText, changed.ShownPlanNote);
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheKeyboardReadsThePlanNoteOfADrawnReviewFromTheConfirmButton(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var window = new PublishReviewWindow(new PublishReviewViewModel(ReviewPlan(true, false, false), ""));
            Show(window);
            try
            {
                Settle(window);
                Assert.False(ById<TextBlock>(window, "txtReviewPlanNote").IsVisible);
                var confirm = ById<System.Windows.Controls.Button>(window, "btnReviewConfirm");
                Assert.NotNull(confirm.FocusVisualStyle);
                Assert.Contains("Planned from the last check.", AutomationProperties.GetHelpText(confirm));
                KeyPress.TabTo(window, ById<ButtonBase>(window, "btnReviewBack"), confirm);
                AssertTooltipOfKeyboardFocus(confirm, "ConfigMgr is read again when you confirm.");
            }
            finally { window.Close(); }

            var other = new PublishReviewWindow(new PublishReviewViewModel(ReviewPlan(true, false, false), "WO-1"));
            Show(other);
            try
            {
                Settle(other);
                var note = ById<TextBlock>(other, "txtReviewPlanNote");
                Assert.True(note.IsVisible);
                Assert.Equal(other.ViewModel.PlanNoteText, note.Text);
            }
            finally { other.Close(); }
        });
    }

    // No call of the limit here: the window gets a size beyond the work area before it opens, and its own code must limit it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReviewAndTheResultsWindowsLimitThemselvesToTheWorkArea(bool results)
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            Window window = results
                ? new PublishResultsWindow(Results(PublishDestinationKind.Failed, offerRetry: true))
                : new PublishReviewWindow(new PublishReviewViewModel(ReviewPlan(true, true, true), "WO-1"));
            string[] buttons = results ? ["btnResultsDone"] : ["btnReviewBack", "btnReviewConfirm"];
            var area = SystemParameters.WorkArea;
            window.Width = area.Width + 600;
            window.Height = area.Height + 300;
            Show(window);
            try
            {
                Settle(window);
                Assert.True(window.ActualWidth <= area.Width + 0.5, $"The window is {window.ActualWidth:0} px wide in a work area of {area.Width:0}.");
                Assert.True(window.ActualHeight <= area.Height + 0.5, $"The window is {window.ActualHeight:0} px high in a work area of {area.Height:0}.");
                foreach (var id in buttons) AssertInside(window, ById<ButtonBase>(window, id), window.ActualHeight, id);
            }
            finally { window.Close(); }
        });
    }

    // The corners of a dialog are the corners of its window. A rounded border inside the window would leave the square window around it.
    [Fact]
    public void ADialogDrawsNoCornersOfItsOwnAndAsksWindowsForRoundOnes()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            Wpf.Ui.Controls.FluentWindow[] windows =
            [
                new OneClickPlanWindow(Plan(Rows(2)), _folder),
                new PublishReviewWindow(new PublishReviewViewModel(ReviewPlan(true, false, false), "")),
                new PublishResultsWindow(Results(PublishDestinationKind.Failed, offerRetry: true)),
            ];
            foreach (var window in windows)
            {
                Show(window);
                try
                {
                    Settle(window);
                    var frame = Descendants(window).OfType<DialogFrame>().Single();
                    var borders = Descendants(frame).OfType<Border>().Where(b => b.ActualWidth >= frame.ActualWidth - 2.5).ToList();
                    Assert.NotEmpty(borders);
                    Assert.All(borders, b => Assert.Equal(new CornerRadius(0), b.CornerRadius));
                    Assert.Equal(Wpf.Ui.Controls.WindowCornerPreference.Round, window.WindowCornerPreference);
                    Assert.False(window.AllowsTransparency);
                }
                finally { window.Close(); }
            }
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void ThePlanOpensNoLargerThanTheWorkArea(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var window = new OneClickPlanWindow(Plan(Rows(3)), _folder)
            {
                Width = SystemParameters.WorkArea.Width + 600,
                Height = SystemParameters.WorkArea.Height + 300
            };
            Show(window);
            try
            {
                Settle(window);
                Assert.True(window.ActualWidth <= SystemParameters.WorkArea.Width + 0.5, $"The window is {window.ActualWidth:0} px wide.");
                Assert.True(window.ActualHeight <= SystemParameters.WorkArea.Height + 0.5, $"The window is {window.ActualHeight:0} px high.");
                AssertInside(window, ById<ButtonBase>(window, "btnRun"), window.ActualHeight, "btnRun");
            }
            finally { window.Close(); }
        });
    }

    // The work areas of a primary monitor and of a second one that stands to the right and higher.
    [Theory]
    [InlineData(0, 0, 1920, 1040)]
    [InlineData(1920, -300, 1280, 984)]
    public void AWindowThatGrowsNearAnEdgeOfTheWorkAreaKeepsItsHeadAndFootInside(double x, double y, double width, double height)
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var area = new Rect(x, y, width, height);
            Window At(double top, double tall) => new() { Left = area.Left + 100, Top = top, Width = 800, Height = tall };

            var low = At(area.Bottom - 480, 480);
            DialogFrame.Grow(low, 200, area);
            Assert.Equal((680d, area.Bottom - 680), (low.Height, low.Top));

            var high = At(area.Top + 10, 480);
            DialogFrame.Grow(high, 200, area);
            Assert.Equal((680d, area.Top), (high.Height, high.Top));

            var middle = At(area.Top + 200, 480);
            DialogFrame.Grow(middle, 100, area);
            Assert.Equal((580d, area.Top + 150), (middle.Height, middle.Top));

            // A growth that the work area cannot hold stops at its height.
            var tall = At(area.Bottom - 300, 480);
            DialogFrame.Grow(tall, 5000, area);
            Assert.Equal((area.Height, area.Top), (tall.Height, tall.Top));

            // A window whose foot is below the work area comes back also when it does not need more room.
            var off = At(area.Bottom - 100, 480);
            DialogFrame.Grow(off, 0, area);
            Assert.Equal((480d, area.Bottom - 480), (off.Height, off.Top));

            var fitted = At(area.Bottom - 100, 480);
            DialogFrame.FitToWorkArea(fitted, area);
            Assert.Equal(area.Bottom - 480, fitted.Top);
        });
    }

    [Fact]
    public void APlanAtTheBottomOfTheScreenThatGrowsKeepsItsFootOnTheScreen()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = new OneClickPlanWindow(Plan(Rows(60)), _folder);
            Show(window);
            try
            {
                Settle(window);
                var area = SystemParameters.WorkArea;
                window.Height = window.MinHeight;
                window.Left = area.Left + 20;
                window.Top = area.Bottom - window.MinHeight;
                Settle(window);
                DialogFrame.Grow(window, 160);
                Settle(window);
                Assert.True(window.Top >= area.Top - 0.5 && window.Top + window.ActualHeight <= area.Bottom + 0.5,
                    $"The window is at {window.Top:0} and {window.ActualHeight:0} px high in a work area that ends at {area.Bottom:0}.");
                AssertInside(window, ById<ButtonBase>(window, "btnRun"), window.ActualHeight, "btnRun");
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void AReplanReadsTheSettingsOnceAndEachDefinitionIsReadWhenThePlanIsBuilt()
    {
        var rows = Rows(6);
        int loads = 0, definitions = 0;
        var settings = new AppSettings { OneClick = new() { TrackedApplications = rows.Select(r => r.Uid).ToArray() } };
        var sources = new OneClickPlanSources(() => { loads++; return settings; }, true, rows, p => { definitions++; return p.Uid; });
        Assert.Equal((0, 6), (loads, definitions));

        var model = Plan(rows, sources.PlanSettings, sources.Supersedes);
        Assert.Equal((1, 6), (loads, definitions));
        Assert.Equal(6, model.Rows.Count);
        var replans = model.RefreshCount;
        foreach (var row in model.Rows.Take(3)) row.Include = !row.Include;
        model.Rows[3].ConfigMgr = !model.Rows[3].ConfigMgr;

        Assert.Equal(replans + 4, model.RefreshCount);
        Assert.Equal((5, 6), (loads, definitions));
    }

    [Fact]
    public void TheSupersedenceOfARowFollowsTheLastReadOfTheSettings()
    {
        var row = Rows(1)[0];
        var settings = new AppSettings { Supersedence = new() };
        var sources = new OneClickPlanSources(() => settings, true, [row], _ => "id");
        sources.PlanSettings();

        Assert.Equal(SupersedenceSettingsEditor.EffectiveMode(settings.Supersedence, "id") != SupersedenceMode.Off, sources.Supersedes(row));
        // A PS1 packager decides by its own script, so the plan says nothing about it.
        Assert.False(sources.Supersedes(new PackagerInfo { Uid = "ps1", Application = "Script" }));
    }

    private static readonly string LongMessage = string.Join(" ", Enumerable.Repeat("The destination kept the older version of this application.", 8));

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void ALongMessageOfAnyStateShowsWholeAlsoAfterASort(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            (string Name, PublishDestinationResult Cell)[] states =
            [
                ("Alpha", new("ConfigMgr", PublishDestinationKind.Published, "", "Warning. " + LongMessage) { Warning = true }),
                ("Bravo", new("ConfigMgr", PublishDestinationKind.Blocked, "", "Blocked. " + LongMessage)),
                ("Charlie", new("ConfigMgr", PublishDestinationKind.NotSupported, "", "Not supported. " + LongMessage)),
                ("Delta", new("ConfigMgr", PublishDestinationKind.Skipped, "", "Skipped. " + LongMessage)),
                ("Echo", new("ConfigMgr", PublishDestinationKind.Published, "", "") { Created = true }),
            ];
            var rows = states.Select(s => (s.Name, new PublishRowResult(s.Name, "1.0", [s.Cell]))).ToList();
            var model = new PublishResultsViewModel(rows, false, ["ConfigMgr"]);
            var window = new PublishResultsWindow(model);
            Show(window);
            try
            {
                Settle(window);
                var grid = ById<DataGrid>(window, "gridResultsMatrix");
                void AssertWhole(string when)
                {
                    for (var i = 0; i < grid.Items.Count; i++)
                    {
                        var row = Row(grid, i);
                        Settle(window);
                        var line = (ResultLine)row.Item;
                        Assert.True(double.IsNaN(row.Height), $"{when}: the row of {line.Application} has a fixed height of {row.Height} px.");
                        var words = Descendants(row).OfType<TextBlock>().Single(t => t.Text == line.Result);
                        Assert.True(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(words) is null && words.ActualHeight <= row.ActualHeight,
                            $"{when}: the message of {line.Application} is {words.ActualHeight:0} px high in a row of {row.ActualHeight:0} px.");
                        if (line.Application != "Echo") Assert.True(row.ActualHeight > 40, $"{when}: the row of {line.Application} is {row.ActualHeight:0} px high.");
                        if (i == 0) Assert.True(row.ActualHeight >= 32 - 0.5, $"{when}: the first row is {row.ActualHeight:0} px high; a row of a window table is 32 px at least.");
                        if (line.Application == "Echo") Assert.True(row.ActualHeight <= 32 + 0.5, $"{when}: the row of Echo has no message and is {row.ActualHeight:0} px high; a row of a window table is 32 px.");
                    }
                }
                AssertWhole("as opened");
                grid.Items.SortDescriptions.Add(new SortDescription("Application", ListSortDirection.Descending));
                Settle(window);
                Assert.Equal("Echo", ((ResultLine)grid.Items[0]).Application);
                AssertWhole("sorted");
                grid.Items.SortDescriptions.Clear();
                Settle(window);
                AssertWhole("sorted back");
            }
            finally { window.Close(); }
        });
    }

    private static PublishResultsViewModel Results(PublishDestinationKind intune, bool offerRetry, bool several = true)
    {
        List<PublishDestinationResult> cells = [new("ConfigMgr", PublishDestinationKind.Published, "", "") { Created = true }];
        if (several) cells.Add(new("Intune", intune, "content upload", "The upload of the content failed."));
        else cells = [new("ConfigMgr", intune, "stage", "The stage failed.")];
        return new PublishResultsViewModel([("App1", new PublishRowResult("u1", "1.1", cells))], false, several ? ["ConfigMgr", "Intune"] : ["ConfigMgr"], offerRetry);
    }

    [Theory]
    // A failed destination that has no retry.
    [InlineData(PublishDestinationKind.Failed, true, true, "Review Failed Application and Show Failure Messages are")]
    // Nothing failed, and a destination is blocked.
    [InlineData(PublishDestinationKind.Blocked, true, true, "Show Failure Messages is")]
    // One system, with no retry.
    [InlineData(PublishDestinationKind.Failed, false, false, "Review Failed Application is")]
    public void TheResultsSayWhatTheRowMenuHas(PublishDestinationKind kind, bool offerRetry, bool several, string start)
    {
        var model = Results(kind, offerRetry, several);
        Assert.StartsWith(start + " in the menu of the result row.", model.RowMenuHelp);
        Assert.Equal(model.RowMenuHelp, model.RowMenuTip);
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = new PublishResultsWindow(model);
            Show(window);
            try
            {
                Settle(window);
                var help = ById<TextBlock>(window, "txtResultsRowMenu");
                Assert.True(help.IsVisible);
                Assert.Equal(model.RowMenuHelp, help.Text);
                var ids = window.BuildRowMenu(model.Lines[0]).Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId).ToList();
                Assert.Equal(start.Contains("Review"), ids.Contains("miResultsReview"));
                Assert.Equal(start.Contains("Show Failure"), ids.Contains("miResultsFailureMessages"));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void TheResultsThatTheMockDrawsSayTheRowMenuInTheTooltipAndTheHelpTextOfTheTable()
    {
        var model = Results(PublishDestinationKind.Failed, offerRetry: false);
        Assert.Equal("", model.RowMenuHelp);
        Assert.StartsWith("Review Failed Application and Show Failure Messages are", model.RowMenuTip);
        var success = new PublishResultsViewModel([("App1", new PublishRowResult("u1", "1.1", [new("ConfigMgr", PublishDestinationKind.Published, "", "")]))], false);
        Assert.Equal("", success.RowMenuTip);
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = new PublishResultsWindow(model);
            Show(window);
            try
            {
                Settle(window);
                var grid = ById<DataGrid>(window, "gridResultsMatrix");
                Assert.Equal(model.RowMenuTip, grid.ToolTip);
                Assert.Equal(model.RowMenuTip, AutomationProperties.GetHelpText(grid));
                Assert.DoesNotContain(Descendants(window).OfType<TextBlock>(), t => t.IsVisible && t.Text == model.RowMenuTip);
            }
            finally { window.Close(); }
        });
    }

    private static PublishPlan ReviewPlan(bool configMgr, bool intune, bool wsus)
    {
        var readiness = new PublishReadiness(new SystemsInUse { ConfigMgr = configMgr, Intune = intune, Wsus = wsus }, true, "MCM", @"\\cm01\share", "t", "c",
            true, "wsus01");
        return PublishPlanner.Plan([new PublishPlanApp("u1", "App1 (x64)", "1.1", false) { Site = ConfigMgrFact.None }], readiness.Systems, readiness);
    }

    [Fact]
    public void TheReviewShowsTheIntuneReviewAsTextWhereTheRunCanAskIt()
    {
        Assert.Contains(PublishReviewViewModel.IntuneReviewText, new PublishReviewViewModel(ReviewPlan(false, true, false), "").RiskText);
        Assert.Contains(PublishReviewViewModel.IntuneReviewText, new PublishReviewViewModel(ReviewPlan(true, true, false), "").RiskText);
        Assert.Equal("", new PublishReviewViewModel(ReviewPlan(true, false, false), "").RiskText);
        // The review of all three systems with no warning is the window of the mock: the tooltip of its button has the prompt.
        var three = new PublishReviewViewModel(ReviewPlan(true, true, true), "");
        Assert.Equal("", three.RiskText);
        Assert.Contains("Intune review", three.ConfirmToolTip);
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = new PublishReviewWindow(new PublishReviewViewModel(ReviewPlan(false, true, false), ""));
            Show(window);
            try
            {
                Settle(window);
                var text = ById<TextBlock>(window, "txtReviewRisk");
                Assert.True(text.IsVisible);
                Assert.Contains("Intune review", text.Text);
            }
            finally { window.Close(); }
        });
    }
}
