using System.Reflection;
using System.Windows;
using ApplicationPackagerEngine.Services;
using Microsoft.Extensions.DependencyInjection;
using ApplicationPackagerUI.Views.Pages;
using ApplicationPackagerUI.Views.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Controls;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using Wpf.Ui.Appearance;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ToolTip = System.Windows.Controls.ToolTip;
using Size = System.Windows.Size;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-223 (window test): next to the ConfigMgr state of the context strip stands a small bold button "Test" with an edge and a fill at rest. A
/// press tests the connection again, with the mouse, the Tab key and Enter or Space. The status text keeps the normal weight (D-07: status
/// text is not bold, text in buttons is bold). The strip fits a 1024 px window, in both themes, in the states failed, not verified and connected.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ContextStripReconnectWindowTests
{
    private const string TestButtonId = "btnContextTestConnection";

    private static AppSettings Settings() => new()
    {
        SiteCode = "MCM", ProviderMachine = "cm01.contoso.com", FileShareRoot = "\\\\cm01\\share",
        Systems = new SystemsInUse { ConfigMgr = true, Intune = true, Wsus = true, }
    };

    private sealed record Parts(Window Window, ContextStrip Strip, SiteStateService State, List<int> Runs, List<string> Announcements);

    private static Parts Open(ApplicationTheme theme, Func<SiteStateService, Task> test, ConfigMgrConnectionState first, string reason = "The site did not answer.")
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(theme));
        var settings = Settings();
        settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
        settings.Wsus.ServerName = "wsus01";
        var state = new SiteStateService(() => settings, () => true);
        var runs = new List<int>();
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => { runs.Add(runs.Count + 1); return test(state); });
        state.SetConfigMgrConnection(first, first == ConfigMgrConnectionState.Failed ? reason : "");
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, reconnector), VerticalAlignment = VerticalAlignment.Top };
        var announcements = new List<string>();
        strip.Announced += announcements.Add;
        var window = new Window { Width = 1024, Height = 720, WindowStyle = WindowStyle.None, Content = strip };
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ApplicationBackgroundBrush");
        RenderKit.Show(window);
        return new Parts(window, strip, state, runs, announcements);
    }

    /// <summary>Opens the strip, runs the checks and closes the window also when a check fails, so the cleanup of the application does not hide the failure.</summary>
    private static void With(ApplicationTheme theme, Func<SiteStateService, Task> test, Action<Parts> checks,
        ConfigMgrConnectionState first = ConfigMgrConnectionState.Failed, string reason = "The site did not answer.")
    {
        RenderKit.WithApplication(theme, () =>
        {
            var parts = Open(theme, test, first, reason);
            try { checks(parts); }
            finally { parts.Window.Close(); }
        });
    }

    private static Task Connected(SiteStateService s)
    {
        s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
        s.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);
        return Task.CompletedTask;
    }

    private static Button TestButton(ContextStrip strip) => RenderKit.ById<Button>(strip, TestButtonId);

    private static void Invoke(Button button) =>
        ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    private static List<string> TextsOf(DependencyObject root) => RenderKit.Descendants(root).OfType<TextBlock>().Select(t => t.Text).ToList();

    private static TextBlock StatusText(ContextStrip strip, string text) =>
        RenderKit.Descendants(strip).OfType<TextBlock>().Single(t => t.Text == text && !RenderKit.Descendants(TestButton(strip)).Contains(t));

    public static IEnumerable<object[]> ThemesAndStates()
    {
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            foreach (var state in new[] { ConfigMgrConnectionState.Failed, ConfigMgrConnectionState.Unknown, ConfigMgrConnectionState.Connected })
                yield return [theme, state];
    }

    private static string WordOf(ConfigMgrConnectionState state) => state switch
    {
        ConfigMgrConnectionState.Failed => "ConfigMgr connection failed",
        ConfigMgrConnectionState.Unknown => "ConfigMgr not verified",
        _ => "ConfigMgr connected"
    };

    [Theory]
    [MemberData(nameof(ThemesAndStates))]
    public void TheStatusTextIsNormalAndASeparateBoldButtonStandsBesideIt(ApplicationTheme theme, ConfigMgrConnectionState state) => With(theme, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            Assert.True(button.IsVisible && button.IsEnabled);
            Assert.True(button.IsTabStop && button.Focusable);
            Assert.Equal(["Test"], TextsOf(button).Where(t => t.Length > 0).ToList());
            Assert.True(button.FontWeight.ToOpenTypeWeight() >= 600, "The text of a button is bold (D-07).");

            // The status text is outside the button and is not bold (D-07).
            var status = StatusText(p.Strip, WordOf(state));
            Assert.True(status.FontWeight.ToOpenTypeWeight() < 600, "The status text is not bold (D-07).");

            var peer = UIElementAutomationPeer.CreatePeerForElement(button);
            Assert.Equal("Test ConfigMgr connection", peer.GetName());
            Assert.Equal(TestButtonId, peer.GetAutomationId());
            Assert.StartsWith("Tests ", peer.GetHelpText());
        }, state);

    [Theory]
    [MemberData(nameof(ThemesAndStates))]
    public void TheButtonHasAnEdgeAndAFillAtRestAndTheTextsAreReadable(ApplicationTheme theme, ConfigMgrConnectionState state) => With(theme, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            Assert.Equal(System.Windows.Input.Cursors.Hand, button.Cursor);

            // At rest the button shows an edge: the pixel row at its top differs from the strip behind it.
            var strip = (FrameworkElement)p.Strip.FindName("Strip");
            var behind = RenderKit.MostCommon(RenderKit.Pixels(p.Window, strip, $"strip-{state}-{theme}"));
            var face = RenderKit.Pixels(p.Window, button);
            var width = (int)Math.Floor(button.RenderSize.Width);
            var edge = face[(face.Count / Math.Max(1, face.Count / width) / 2)];
            Assert.True(RenderKit.Contrast(edge, behind) >= 1.2 || RenderKit.Contrast(RenderKit.MostCommon(face), behind) >= 1.05,
                $"The button has no visible edge or fill at rest: edge {edge}, fill {RenderKit.MostCommon(face)}, strip {behind}.");

            // D-15: text at 4.5:1 or more, the status text and the text of the button.
            var status = StatusText(p.Strip, WordOf(state));
            var statusPixels = RenderKit.Pixels(p.Window, status);
            Assert.True(RenderKit.TextContrast(statusPixels) >= 4.5, $"The status text has a contrast of {RenderKit.TextContrast(statusPixels):0.00}.");
            var label = RenderKit.Descendants(button).OfType<TextBlock>().Single(t => t.Text == "Test");
            var labelPixels = RenderKit.Pixels(p.Window, label);
            Assert.True(RenderKit.TextContrast(labelPixels) >= 4.5, $"The text of the button has a contrast of {RenderKit.TextContrast(labelPixels):0.00}.");
        }, state);

    [Theory]
    [MemberData(nameof(ThemesAndStates))]
    public void TheStripFitsAWindowOf1024PixelsInEveryState(ApplicationTheme theme, ConfigMgrConnectionState state) => With(theme, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            var connections = RenderKit.ById<Button>(p.Strip, "btnContextConnections");
            // The border of the strip has a fixed height: a signal that wrapped to a second line would stand under it and be clipped.
            var border = (FrameworkElement)p.Strip.FindName("Strip");
            RenderKit.AssertInside(p.Window, button, border.ActualHeight, TestButtonId);
            RenderKit.AssertInside(p.Window, connections, border.ActualHeight, "btnContextConnections");
            Assert.All(RenderKit.Descendants(p.Strip).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0),
                t => RenderKit.AssertInside(p.Window, t, border.ActualHeight, t.Text));
            var testBounds = button.TransformToAncestor(p.Window).TransformBounds(new Rect(button.RenderSize));
            var connectionBounds = connections.TransformToAncestor(p.Window).TransformBounds(new Rect(connections.RenderSize));
            Assert.True(testBounds.Right <= connectionBounds.Left + 0.5, "The test button lies under the Connections button.");
            Assert.True(border.ActualHeight is >= 40 and <= 64, $"The strip is {border.ActualHeight} high.");
        }, state);

    [Fact]
    public void TabFollowsTheOrderOnTheScreenAndEnterAndSpacePressTheButton() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            // The strip stands between two other controls, as in the main window: in a window of its own, Tab wraps whatever the order is.
            var before = new Button { Content = "Before" };
            var after = new Button { Content = "After" };
            p.Window.Content = null;
            var panel = new StackPanel();
            panel.Children.Add(before);
            panel.Children.Add(p.Strip);
            panel.Children.Add(after);
            p.Window.Content = panel;
            RenderKit.Settle(p.Window);
            p.Window.Activate();
            var button = TestButton(p.Strip);
            var connections = RenderKit.ById<Button>(p.Strip, "btnContextConnections");
            Keyboard.Focus(before);
            Assert.True(before.IsKeyboardFocused);

            // Tab follows the order on the screen: Test, then Connections, then the next control. Shift+Tab goes back the same way.
            before.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(button, Keyboard.FocusedElement);
            button.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(connections, Keyboard.FocusedElement);
            connections.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.Same(after, Keyboard.FocusedElement);
            after.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            Assert.Same(connections, Keyboard.FocusedElement);
            connections.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            Assert.Same(button, Keyboard.FocusedElement);
            Keyboard.Focus(button);

            var source = PresentationSource.FromVisual(button)!;
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            RenderKit.Settle(p.Window);
            Assert.Single(p.Runs);

            p.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
            button = TestButton(p.Strip);
            Keyboard.Focus(button);
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyUpEvent });
            RenderKit.Settle(p.Window);
            Assert.Equal(2, p.Runs.Count);
        });

    [Fact]
    public void ThePressRunsTheTestShowsTheNewStateKeepsTheButtonAndAnnouncesTheResult() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            Invoke(button);
            RenderKit.Settle(p.Window);

            Assert.Single(p.Runs);
            Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
            Assert.Contains("ConfigMgr connected", TextsOf(p.Strip));
            Assert.Same(button, TestButton(p.Strip));
            // A screen reader hears the result: the strip raises a notification with the new state.
            Assert.Equal(["ConfigMgr connected."], p.Announcements);
        });

    [Fact]
    public void AFailedPressAnnouncesTheReason() => With(ApplicationTheme.Light, s =>
        {
            s.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
            return Task.CompletedTask;
        },
        p =>
        {
            Invoke(TestButton(p.Strip));
            RenderKit.Settle(p.Window);
            Assert.Equal(["ConfigMgr connection failed. The site did not answer."], p.Announcements);
        });

    [Fact]
    public void ABackgroundResultIsNotAnnounced() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            p.State.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);
            RenderKit.Settle(p.Window);
            Assert.Empty(p.Announcements);
        });

    // An automation Invoke is asynchronous: the click reaches the button when the dispatcher runs. A press counts only after its click arrived.
    private static void Press(Button button, Window window)
    {
        var clicks = 0;
        RoutedEventHandler count = (_, _) => clicks++;
        button.Click += count;
        try
        {
            Invoke(button);
            StaTestHelper.PumpUntil(() => clicks == 1, StaTestHelper.DispatcherStateWait);
        }
        finally { button.Click -= count; }
        RenderKit.Settle(window);
    }

    // The continuation that ends the test runs on the thread pool (the strip must take the change from another thread), or at once on the thread of the test.
    [Theory]
    [InlineData(ApplicationTheme.Light, false)]
    [InlineData(ApplicationTheme.Dark, false)]
    [InlineData(ApplicationTheme.Light, true)]
    [InlineData(ApplicationTheme.Dark, true)]
    public void TheStatusShowsTestingWhileATestRunsAndASecondPressThatIsHandledStartsNoSecondTest(ApplicationTheme theme, bool endsOnThePressThread)
    {
        var gate = new TaskCompletionSource();
        var options = endsOnThePressThread ? TaskContinuationOptions.ExecuteSynchronously : TaskContinuationOptions.RunContinuationsAsynchronously;
        With(theme,
            s =>
            {
                s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
                return gate.Task.ContinueWith(_ => s.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer."), CancellationToken.None, options, TaskScheduler.Default);
            },
            p =>
            {
                var button = TestButton(p.Strip);
                Press(button, p.Window);
                Assert.Contains("ConfigMgr testing", TextsOf(p.Strip));
                Assert.Single(p.Runs);

                // The second press has reached the button (Press waits for its click) and joined the test that runs: no second test starts.
                Press(TestButton(p.Strip), p.Window);
                Assert.Single(p.Runs);
                Assert.Contains("ConfigMgr testing", TextsOf(p.Strip));

                gate.SetResult();
                // The state changes on the thread that ends the test, and the strip is redrawn later on the thread of the window: wait for the text,
                // not for the state, or the check can run between the two.
                StaTestHelper.PumpUntil(() => p.State.ConfigMgr == ConfigMgrConnectionState.Failed && TextsOf(p.Strip).Contains("ConfigMgr connection failed"), StaTestHelper.FakeStateWait);
                RenderKit.Settle(p.Window);
                Assert.Contains("ConfigMgr connection failed", TextsOf(p.Strip));
                Assert.Same(button, TestButton(p.Strip));
                Assert.Single(p.Runs);
            });
    }

    [Fact]
    public void ALongTipWrapsInABoxOfLimitedWidthAndNamesTheSiteAndTheReason() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            RenderKit.Settle(p.Window);
            var text = Assert.IsType<string>(button.ToolTip);
            Assert.StartsWith("Tests ", text);
            Assert.Contains("site MCM", text);
            Assert.Contains("The site did not answer.", text);

            // The tip is a bound text; the tip style of the strip shows it in a wrapping block with a maximum width, so that a long tip is not one line across the screen.
            var style = Assert.IsType<Style>(p.Strip.FindResource(typeof(ToolTip)));
            var template = Assert.IsType<DataTemplate>(style.Setters.OfType<Setter>().Single(s => s.Property == ContentControl.ContentTemplateProperty).Value);
            var block = Assert.IsType<TextBlock>(template.LoadContent());
            Assert.Equal(TextWrapping.Wrap, block.TextWrapping);
            Assert.InRange(block.MaxWidth, 200, 420);
            block.Text = new string('w', 8).PadRight(8) + string.Join(' ', Enumerable.Repeat("word", 60));
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(block.DesiredSize.Width <= 420 + 0.5, $"The tip is {block.DesiredSize.Width:0} px wide.");
            Assert.True(block.DesiredSize.Height > 3 * block.FontSize, "The tip did not wrap.");
        });

    // Review 2, N3: the view model is shared by the strips of the dialogs. A strip that was closed does not hear it any more.

    [Fact]
    public void AStripThatWasClosedStopsAnnouncingAndAnOpenOneAnnouncesOnce() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        var shared = new ContextStripViewModel(state, reconnector);

        ContextStrip Open(out Window window, out List<string> said)
        {
            var strip = new ContextStrip { DataContext = shared, Compact = true, VerticalAlignment = VerticalAlignment.Top };
            var heard = new List<string>();
            strip.Announced += heard.Add;
            window = new Window { Width = 900, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            said = heard;
            return strip;
        }

        int Listeners() => ((Delegate?)typeof(ContextStripViewModel).GetField("AnnouncedFor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(shared))?.GetInvocationList().Length ?? 0;
        var first = Open(out var firstWindow, out var firstSaid);
        Assert.Equal(1, Listeners());
        firstWindow.Close();
        RenderKit.Settle(firstWindow);
        // The closed strip is not kept by the shared view model.
        Assert.Equal(0, Listeners());
        var second = Open(out var secondWindow, out var secondSaid);
        try
        {
            Assert.Equal(1, Listeners());
            Invoke(TestButton(second));
            RenderKit.Settle(secondWindow);

            Assert.Empty(firstSaid);
            Assert.Equal(["ConfigMgr connected."], secondSaid);
            Assert.NotNull(first);
        }
        finally { secondWindow.Close(); }
    });

    // Review 2, N12: the strip of a dialog is the Compact one, and it has the test button too. It fits the narrowest dialog.

    public static IEnumerable<object[]> ThemesAndNarrowWidths()
    {
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            foreach (var width in new[] { 800.0, 900.0, 1000.0, 1370.0 })
                foreach (var state in new[] { ConfigMgrConnectionState.Failed, ConfigMgrConnectionState.Unknown })
                    foreach (var configured in new[] { true, false })
                        yield return [theme, width, state, configured];
    }

    // Review 3, D7: the strip of a dialog keeps its one line of 43 px with the longest words (Intune and WSUS not configured, the longest host)
    // at the narrowest dialog (900 px) and in a window that a small work area made narrower still (800 px, DialogFrame.FitToWorkArea).
    [Theory]
    [MemberData(nameof(ThemesAndNarrowWidths))]
    public void TheCompactStripOfADialogFitsANarrowWindow(ApplicationTheme theme, double width, ConfigMgrConnectionState state, bool configured) => RenderKit.WithApplication(theme, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(theme));
        var settings = Settings();
        settings.ProviderMachine = "configmgr-primary-01.corp.contoso.com";
        if (configured)
        {
            settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
            settings.Wsus.ServerName = "wsus01";
        }
        var app = new SiteStateService(() => settings, () => true);
        app.SetConfigMgrConnection(state, state == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
        var strip = new ContextStrip
        {
            DataContext = new ContextStripViewModel(app, new ConfigMgrReconnector(app, new FailureLogThrottle(app), _ => Task.CompletedTask)), Compact = true, VerticalAlignment = VerticalAlignment.Top
        };
        // A dialog of 900 px on a work area of the given width: the window is no wider than the area and its minimum is lowered with it.
        var window = new Window { Width = Math.Max(width, 900), MinWidth = 900, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
        ApplicationPackagerUI.Controls.Mock.DialogFrame.FitToWorkArea(window, new Rect(0, 0, width, 600));
        Assert.Equal(Math.Min(width, 900), window.MinWidth);
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ApplicationBackgroundBrush");
        RenderKit.Show(window);
        try
        {
            var border = (FrameworkElement)strip.FindName("Strip");
            Assert.Equal(DialogStripHeight, border.MinHeight);
            AssertNotGrown(border, $"compact strip, {width} px");
            Assert.Equal(width, window.ActualWidth);
            // Review 4, F9: the site text has a tip with the host, whole, for the case that the strip trims or hides the host.
            var siteText = RenderKit.ById<TextBlock>(strip, "txtStripSite");
            Assert.Contains("configmgr-primary-01.corp.contoso.com", siteText.ToolTip as string ?? "");
            // Review 4, F8: a wide dialog shows the long host whole. Review 5, N10: a host shows with the least width or more, else it is hidden.
            var host = RenderKit.ById<TextBlock>(strip, "txtStripHost");
            Assert.True(!host.IsVisible || host.ActualWidth >= ContextStrip.MinimumHostWidth - 0.5, $"The host shows in {host.ActualWidth} px.");
            if (width >= 1100)
            {
                host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(host.IsVisible && host.ActualWidth + 0.5 >= host.DesiredSize.Width - host.Margin.Left - host.Margin.Right,
                    $"The host is trimmed to {host.ActualWidth} px in a window of {width}.");
            }
            var button = TestButton(strip);
            RenderKit.AssertInside(window, button, border.ActualHeight, TestButtonId);
            // One line: every text stands within the 43 px of the strip, and the signals did not wrap.
            Assert.All(RenderKit.Descendants(strip).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0),
                t => RenderKit.AssertInside(window, t, border.ActualHeight, t.Text));
            var bounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            Assert.True(bounds.Right <= window.ActualWidth - 17, $"The test button reaches {bounds.Right} in a window of {window.ActualWidth}.");
            var signals = RenderKit.Descendants(strip).OfType<ItemsControl>().Single();
            Assert.True(signals.ActualHeight < 2 * 26, $"The signals wrap to a second line: {signals.ActualHeight} px high.");
            var last = signals.TransformToAncestor(window).TransformBounds(new Rect(signals.RenderSize));
            Assert.True(last.Right <= window.ActualWidth - 17, $"The signals reach {last.Right} in a window of {window.ActualWidth}.");
            RenderKit.Pixels(window, border, $"compact-{state}-{(configured ? "configured" : "notconfigured")}-{theme}-{width:0}");
        }
        finally { window.Close(); }
    });

    // Review 5, N9 and review 6, M8: a MODEL of the main window: a grid with the pane of 216 px and the strip with a margin of 24 px at both sides. The
    // real window has its own test (TheStripOfTheRealMainWindow...). The strip keeps its one line of 51 px where it fits (a window of 1116 px and wider),
    // and below that the signals go to a second line, which fits in the same height. The host shows only with 72 px or more.

    public static IEnumerable<object[]> MainStripCases()
    {
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            foreach (var width in new[] { 900.0, 1024.0, 1200.0, 1370.0 })
                foreach (var configured in new[] { true, false })
                    yield return [theme, width, configured];
    }

    [Theory]
    [MemberData(nameof(MainStripCases))]
    public void TheModelOfTheMainStripInAGridOfThePaneAndTheMarginLosesNothingAtEveryWidth(ApplicationTheme theme, double width, bool configured) => RenderKit.WithApplication(theme, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(theme));
        var settings = Settings();
        settings.ProviderMachine = "configmgr-primary-01.corp.contoso.com";
        if (configured)
        {
            settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
            settings.Wsus.ServerName = "wsus01";
        }
        var app = new SiteStateService(() => settings, () => true);
        app.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(app, new ConfigMgrReconnector(app, new FailureLogThrottle(app), _ => Task.CompletedTask)), VerticalAlignment = VerticalAlignment.Top };
        // The grid of the window: the pane, then the header with its margin (Shell.xaml).
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Top };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        strip.Margin = new Thickness(24, 0, 24, 0);
        Grid.SetColumn(strip, 1);
        grid.Children.Add(strip);
        var window = new Window { Width = width, Height = 300, WindowStyle = WindowStyle.None, Content = grid };
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ApplicationBackgroundBrush");
        RenderKit.Show(window);
        try
        {
            var border = (FrameworkElement)strip.FindName("Strip");
            Assert.Equal(MainStripHeight, border.MinHeight);
            Assert.True(border.ActualHeight >= border.MinHeight);
            // The signals wrap in a strip narrower than the rest width (a window of about 1116 px); their two lines fit in the 51 px of the strip.
            var signalsHeight = RenderKit.Descendants(strip).OfType<ItemsControl>().Single().ActualHeight;
            Assert.True(border.ActualHeight >= signalsHeight, $"The strip is {border.ActualHeight} px high, the signals {signalsHeight} px.");
            Assert.All(RenderKit.Descendants(strip).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0),
                t => RenderKit.AssertInside(window, t, border.ActualHeight, t.Text));
            var connections = RenderKit.ById<Button>(strip, "btnContextConnections");
            RenderKit.AssertInside(window, connections, border.ActualHeight, "Connections");
            var signals = RenderKit.Descendants(strip).OfType<ItemsControl>().Single();
            var signalsBox = signals.TransformToAncestor(window).TransformBounds(new Rect(signals.RenderSize));
            var connectionsBox = connections.TransformToAncestor(window).TransformBounds(new Rect(connections.RenderSize));
            Assert.True(signalsBox.Right <= connectionsBox.Left + 0.5, $"The signals reach {signalsBox.Right}, the button Connections starts at {connectionsBox.Left}.");
            var host = RenderKit.ById<TextBlock>(strip, "txtStripHost");
            Assert.True(!host.IsVisible || host.ActualWidth >= ContextStrip.MinimumHostWidth - 0.5, $"The host shows in {host.ActualWidth} px.");
            Assert.Contains("configmgr-primary-01.corp.contoso.com", RenderKit.ById<TextBlock>(strip, "txtStripSite").ToolTip as string ?? "");
            if (width >= 1200)
            {
                AssertNotGrown(border, $"strip in a window of {width} px");
                Assert.True(signals.ActualHeight < 2 * 26, $"The signals wrap to a second line: {signals.ActualHeight} px high.");
            }
            if (width >= 1370)
            {
                host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(host.IsVisible && host.ActualWidth + 0.5 >= host.DesiredSize.Width - host.Margin.Left - host.Margin.Right, $"The host is trimmed to {host.ActualWidth} px.");
            }
            RenderKit.Pixels(window, border, $"main-{(configured ? "configured" : "notconfigured")}-{theme}-{width:0}");
        }
        finally { window.Close(); }
    });

    // Review 6, M8 and M9: the real MainWindow. The strip is the header of the navigation view: the pane of 216 px and the margin of 24 px at both sides
    // take 264 px, so the strip is the window width minus 264 px (936 px in the default window of 1200 px). Where the signals do not fit one line
    // (a strip narrower than MainRestWidth, a window narrower than about 1116 px) they go to a second line. Measured: the two lines of the signals take
    // about 50 px and fit in the 51 px of the strip, so at the supported sizes (900 px and wider) the strip keeps its height. The border has a
    // minimum height, not a fixed one: below the supported width a third line makes it grow (the test of the model at 800 px).

    private static ServiceProvider RealWindowServices(ContextStripViewModel strip)
    {
        var services = new ServiceCollection().AddPackagerServices().AddSidebar();
        Wpf.Ui.DependencyInjection.ServiceCollectionExtensions.AddNavigationViewPageProvider(services);
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<SiteManager>();
        services.AddSingleton<Wpf.Ui.INavigationService, Wpf.Ui.NavigationService>();
        services.AddSingleton<Wpf.Ui.ISnackbarService, Wpf.Ui.SnackbarService>();
        services.AddSingleton<Wpf.Ui.IContentDialogService, Wpf.Ui.ContentDialogService>();
        // The strip of the window has a state (no reconnector service: it would start a timer and a network hook).
        services.AddSingleton(strip);
        // The closing of the window stops a run of the page: the page view model is a shell without its constructor, which has no run to stop.
        services.AddSingleton(_ => (ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel)));
        services.AddSingleton<MainWindow>();
        foreach (var type in new[] { typeof(PackagesPage), typeof(AddAppPage), typeof(AddFilePage), typeof(SettingsPage),
                     typeof(DetectionTesterPage), typeof(MaintenanceWindowsPage), typeof(CollectionCompliancePage), typeof(InstallerAnalysisPage),
                     typeof(DeploymentHelperPage), typeof(DpContentManagerPage), typeof(PivotsScriptsPage), typeof(SiteHygienePage) })
            services.AddSingleton(type, _ => new Page { Tag = type });
        return services.BuildServiceProvider();
    }

    public static IEnumerable<object[]> RealWindowCases()
    {
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            foreach (var width in new[] { 900, 1024, 1200, 1370 })
                foreach (var configured in new[] { true, false })
                    yield return [theme, width, configured];
    }

    [Theory]
    [MemberData(nameof(RealWindowCases))]
    public void TheStripOfTheRealMainWindowKeepsEverythingInsideItsBorderAtEveryWidth(ApplicationTheme theme, int width, bool configured)
    {
        var root = Path.Combine(Path.GetTempPath(), "apd-realstrip-" + Guid.NewGuid().ToString("N"));
        var saved = Environment.GetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable);
        Environment.SetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable, root);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ApplicationPackagerUI.Services.SettingsService.SettingsPath)!);
            File.WriteAllText(ApplicationPackagerUI.Services.SettingsService.SettingsPath,
                $$"""{ "FirstRunCompleted": true, "SiteCode": "MCM", "SiteCodeSaved": true, "ProviderMachine": "configmgr-primary-01.corp.contoso.com", "WindowWidth": {{width}}, "WindowHeight": 800, "PaneOpen": true }""");
            RenderKit.WithApplication(theme, () =>
            {
                Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(theme));
                using var scope = SiteContext.Scope(null, root);
                var settings = Settings();
                settings.ProviderMachine = "configmgr-primary-01.corp.contoso.com";
                if (configured)
                {
                    settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
                    settings.Wsus.ServerName = "wsus01";
                }
                var app = new SiteStateService(() => settings, () => true);
                app.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
                using var provider = RealWindowServices(new ContextStripViewModel(app, new ConfigMgrReconnector(app, new FailureLogThrottle(app), _ => Task.CompletedTask)));
                var window = provider.GetRequiredService<MainWindow>();
                window.Left = -32000;
                window.Top = -32000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = theme });
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                ApplicationHostService.ShowMainWindow(window);
                // Review 7, F11: the window closes first, also when a check fails, and the provider is disposed after it (the using above ends later).
                try
                {
                RenderKit.Settle(window);
                var where = $"{theme} {width} px {(configured ? "configured" : "not configured")}";
                var content = (FrameworkElement)window.Content;

                var strip = RenderKit.ById<ContextStrip>(content, "pnlContextStrip");
                var border = (FrameworkElement)strip.FindName("Strip");
                var signals = RenderKit.Descendants(strip).OfType<ItemsControl>().Single();
                var connections = RenderKit.ById<Button>(strip, "btnContextConnections");
                var host = RenderKit.ById<TextBlock>(strip, "txtStripHost");
                var box = (FrameworkElement el) => el.TransformToAncestor(content).TransformBounds(new Rect(el.RenderSize));

                // The model of the strip is right: the header is about 264 px narrower than the window.
                Assert.InRange(content.ActualWidth - strip.ActualWidth, 250, 280);
                var wraps = strip.ActualWidth < ContextStrip.MainRestWidth;
                Assert.Equal(width < 1116, wraps);
                // The strip holds its content: its border is at least as high as the signals; the signals have a second line exactly where they wrap.
                Assert.True(border.ActualHeight >= signals.ActualHeight, $"{where}: the strip is {border.ActualHeight} px high, the signals {signals.ActualHeight} px.");
                Assert.True(wraps == signals.ActualHeight > 40, $"{where}: the signals are {signals.ActualHeight} px high; wrapping expected: {wraps}.");
                AssertNotGrown(border, where);
                var strip0 = box(border);
                foreach (var text in RenderKit.Descendants(strip).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0))
                {
                    var b = box(text);
                    Assert.True(b.Bottom <= strip0.Bottom + 0.5 && b.Right <= strip0.Right + 0.5, $"{where}: '{text.Text}' stands at {b} outside the strip {strip0}.");
                }
                Assert.True(box(connections).Bottom <= strip0.Bottom + 0.5, $"{where}: Connections stands outside the strip.");
                Assert.True(box(signals).Right <= box(connections).Left + 0.5, $"{where}: the signals reach the button Connections.");
                // The host: hidden where less than the least width is left (the test of the host measures whole and trimmed).
                var room = strip.ActualWidth - ContextStrip.MainRestWidth - host.Margin.Left;
                Assert.Equal(room >= ContextStrip.MinimumHostWidth, host.IsVisible);
                if (host.IsVisible) Assert.True(host.ActualWidth >= ContextStrip.MinimumHostWidth - 0.5, $"{where}: the host shows in {host.ActualWidth} px.");
                if (width == 1200) Assert.True(host.IsVisible, "The host is hidden in the default window.");
                Assert.Contains("configmgr-primary-01.corp.contoso.com", RenderKit.ById<TextBlock>(strip, "txtStripSite").ToolTip as string ?? "");
                RenderKit.Pixels(window, border, $"mainwindow-{(configured ? "configured" : "notconfigured")}-{theme}-{width}");
                }
                finally { window.Close(); }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable, saved);
            TestCleanup.DeleteDirectory(root);
        }
    }

    // Review 6, M8: the border has a minimum height, not a fixed one. Below the supported width (a window of 800 px: a strip of 536 px) the signals need
    // a third line, and the strip grows with it; a fixed height of 51 px would leave the line outside the border.

    [Fact]
    public void AStripNarrowerThanTheSupportedWidthGrowsWithAThirdLineOfSignals() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var app = new SiteStateService(() => settings, () => true);
        app.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(app, new ConfigMgrReconnector(app, new FailureLogThrottle(app), _ => Task.CompletedTask)), VerticalAlignment = VerticalAlignment.Top, Width = 536, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        var window = new Window { Width = 800, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
        RenderKit.Show(window);
        try
        {
            var border = (FrameworkElement)strip.FindName("Strip");
            var signals = RenderKit.Descendants(strip).OfType<ItemsControl>().Single();
            Assert.True(signals.ActualHeight > 51, $"The signals are {signals.ActualHeight} px high: no third line.");
            Assert.True(border.ActualHeight > 51, $"The strip stays {border.ActualHeight} px high: a fixed height holds it at one size.");
            Assert.True(border.ActualHeight >= signals.ActualHeight, $"The strip is {border.ActualHeight} px high, the signals {signals.ActualHeight} px.");
        }
        finally { window.Close(); }
    });

    // Review 8, F4 and F5: the real main window, measured at several widths with three host names. The host is hidden when less than the least width is
    // left; otherwise it shows whole when the room is as wide as its text and trimmed when it is not. The room is the width of the strip, less the rest width
    // and the margin of the host. The window is measured at the display scale of the machine of the test and at no other: the test makes no claim about a scale.

    public static IEnumerable<object[]> HostCases()
    {
        foreach (var host in new[] { "cm01.contoso.com", "cm01.lab.contoso.com", "configmgr-primary-01.corp.contoso.com" })
            foreach (var width in new[] { 1170, 1190, 1200, 1250, 1370, 1400, 1600 })
                yield return [width, host];
    }

    [Theory]
    [MemberData(nameof(HostCases))]
    public void TheHostOfTheRealMainWindowShowsWholeWhenTheWindowHasRoomForItsTextAndIsHiddenBelowTheLeastWidth(int width, string hostName)
    {
        var root = Path.Combine(Path.GetTempPath(), "apd-realstrip-" + Guid.NewGuid().ToString("N"));
        var saved = Environment.GetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable);
        Environment.SetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable, root);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ApplicationPackagerUI.Services.SettingsService.SettingsPath)!);
            File.WriteAllText(ApplicationPackagerUI.Services.SettingsService.SettingsPath,
                $$"""{ "FirstRunCompleted": true, "SiteCode": "MCM", "SiteCodeSaved": true, "ProviderMachine": "{{hostName}}", "WindowWidth": {{width}}, "WindowHeight": 800, "PaneOpen": true }""");
            RenderKit.WithApplication(ApplicationTheme.Light, () =>
            {
                Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
                using var scope = SiteContext.Scope(null, root);
                var settings = Settings();
                settings.ProviderMachine = hostName;
                settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
                settings.Wsus.ServerName = "wsus01";
                var app = new SiteStateService(() => settings, () => true);
                app.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
                using var provider = RealWindowServices(new ContextStripViewModel(app, new ConfigMgrReconnector(app, new FailureLogThrottle(app), _ => Task.CompletedTask)));
                var window = provider.GetRequiredService<MainWindow>();
                window.Left = -32000;
                window.Top = -32000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = ApplicationTheme.Light });
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                ApplicationHostService.ShowMainWindow(window);
                try
                {
                    RenderKit.Settle(window);
                    var content = (FrameworkElement)window.Content;
                    var strip = RenderKit.ById<ContextStrip>(content, "pnlContextStrip");
                    var border = (FrameworkElement)strip.FindName("Strip");
                    var host = RenderKit.ById<TextBlock>(strip, "txtStripHost");
                    var room = strip.ActualWidth - ContextStrip.MainRestWidth - host.Margin.Left;
                    // The width of the whole text, as the host would take it with no limit.
                    var limit = host.MaxWidth;
                    host.MaxWidth = double.PositiveInfinity;
                    host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    var natural = host.DesiredSize.Width - host.Margin.Left - host.Margin.Right;
                    host.MaxWidth = limit;
                    RenderKit.Settle(window);
                    var where = $"window {width} px (measured {window.ActualWidth:0.#} px), host '{hostName}' ({hostName.Length} characters): strip {strip.ActualWidth:0.#} px, room {room:0.#} px, text {natural:0.#} px, host shows {host.ActualWidth:0.#} px, visible {host.IsVisible}";

                    // The strip is the window less the pane and the margins, and the 1180 px of the docs is this arithmetic: 852 + 8 + 56 + 264.
                    Assert.InRange(content.ActualWidth - strip.ActualWidth, 250, 280);
                    Assert.Equal(room >= ContextStrip.MinimumHostWidth, host.IsVisible);
                    // The window of 1170 px is the one below the 1180 px of the docs, and the window of 1190 px the one above.
                    if (width is 1170 or 1190) Assert.Equal(width == 1190, host.IsVisible);
                    if (host.IsVisible)
                    {
                        if (room >= natural + 1) Assert.True(host.ActualWidth + 0.5 >= natural, $"The host is trimmed in a room that holds it: {where}.");
                        else if (room <= natural - 1) Assert.True(host.ActualWidth + 0.5 < natural && host.ActualWidth <= room + 0.5, $"The host is not trimmed to the room: {where}.");
                    }
                    AssertNotGrown(border, where);
                    // The default window: the host has room for 20 px more than the least width.
                    if (width == 1200) Assert.True(room - ContextStrip.MinimumHostWidth >= 16, where);
                    Assert.Contains(hostName, RenderKit.ById<TextBlock>(strip, "txtStripSite").ToolTip as string ?? "");
                    RenderKit.Pixels(window, border, $"mainwindow-host{hostName.Length}-{width}");
                }
                finally { window.Close(); }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(ApplicationPackagerEngine.Services.AppDataPaths.DataRootVariable, saved);
            TestCleanup.DeleteDirectory(root);
        }
    }

    /// <summary>The height of the one line of the strip of a dialog, in the approved design.</summary>
    private const double DialogStripHeight = 43;

    /// <summary>The height of the strip of the main window, in the approved design (.context { height:51px }). The strip grows only when its signals need a third line.</summary>
    private const double MainStripHeight = 51;

    // The strip has one size while its content fits: it is as high as the least height that the control sets (one line in a dialog, the header of the main
    // window), and no higher. The number of pixels is the value of the control, so the test names the rule and not the number. The value of the design is
    // held once for each kind of strip, against the control (DialogStripHeight, MainStripHeight), and not against each measured layout.
    private static void AssertNotGrown(FrameworkElement border, string where)
    {
        Assert.True(border.MinHeight > 0, $"The strip has no least height: {where}.");
        Assert.True(Math.Abs(border.ActualHeight - border.MinHeight) < 0.5, $"The strip is {border.ActualHeight} px high and its least height is {border.MinHeight} px: {where}.");
    }

    // Names the step that waited too long. The text is built when the step has failed, so it holds the values of that moment and not those of the start.
    private static void Step(Func<string> what, Action step)
    {
        try { step(); }
        catch (TimeoutException ex) { throw new TimeoutException($"Waiting for {what()}: {ex.Message} (thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} queued work items)", ex); }
    }

    // Review 8, F11: the name of a step that failed holds the values of the moment of the failure, not those of the start of the step.
    [Fact]
    public void TheStepNamesTheValuesOfTheMomentOfTheFailureAndNotOfItsStart()
    {
        var state = "Testing";

        var ex = Assert.Throws<TimeoutException>(() => Step(() => $"the state ({state})", () =>
        {
            state = "Failed";
            throw new TimeoutException("late");
        }));

        Assert.Contains("the state (Failed)", ex.Message);
        Assert.DoesNotContain("Testing", ex.Message);
    }

    /// <summary>
    /// The connection test of the multi-strip tests: the state reads Testing at once and Connected when <paramref name="gate"/> is set. The end runs on the thread that sets
    /// the gate (ExecuteSynchronously), so the state does not wait for a thread-pool thread: with the default scheduler the wait for the state failed after 10 seconds in full
    /// runs on CLIENT01 (Q-278). The announcement still comes later: the press that joins the running test continues off the dispatcher and then on it, so the wait for the
    /// announcement has the bound of a state that a test double sets (StaTestHelper.FakeStateWait, three times the 10 seconds that failed; it stops a hang, and
    /// a test ends as soon as the condition holds). A press and a window that becomes active need the dispatcher only (StaTestHelper.DispatcherStateWait).
    /// </summary>
    private static Func<bool, Task> GatedConnectionTest(SiteStateService state, TaskCompletionSource gate) => _ =>
    {
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
        return gate.Task.ContinueWith(_ => state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    };

    // Review 7, F6: two strips share the press of one test. The result goes to the strip that was pressed last (the strip of a dialog over the main window,
    // or the main strip when it was pressed after the dialog), and only to that strip, once.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheResultOfOneTestIsSaidOnceByTheStripThatWasPressedLast(bool dialogFirst) => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var gate = new TaskCompletionSource();
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), GatedConnectionTest(state, gate));
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardMain = new List<string>();
        var heardDialog = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip, bool compact)
        {
            strip = new ContextStrip { DataContext = shared, Compact = compact, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1200, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        var main = Make(heardMain, out var mainStrip, false);
        var dialog = Make(heardDialog, out var dialogStrip, true);
        try
        {
            var (firstStrip, firstWindow, secondStrip, secondWindow) = dialogFirst ? (dialogStrip, dialog, mainStrip, main) : (mainStrip, main, dialogStrip, dialog);
            // Both strips listen before the first press: a strip hears the view model only while it is loaded.
            Assert.True(mainStrip.IsLoaded && dialogStrip.IsLoaded, $"A strip is not loaded: main {mainStrip.IsLoaded}, dialog {dialogStrip.IsLoaded}.");
            Step(() => "the first press", () => Press(TestButton(firstStrip), firstWindow));
            Step(() => "the second press", () => Press(TestButton(secondStrip), secondWindow));
            gate.SetResult();
            // Each condition has its own wait and its own name, and the message is built when the wait has failed: it says which half did not come.
            Step(() => $"the state to read Connected (state {state.ConfigMgr})", () => StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Connected, StaTestHelper.FakeStateWait));
            Step(() => $"the announcement (heard by main {heardMain.Count}, by dialog {heardDialog.Count}; loaded main {mainStrip.IsLoaded}, dialog {dialogStrip.IsLoaded}; state {state.ConfigMgr})",
                () => StaTestHelper.PumpUntil(() => heardMain.Count + heardDialog.Count > 0, StaTestHelper.FakeStateWait));
            RenderKit.Settle(main);
            RenderKit.Settle(dialog);

            Assert.Equal(["ConfigMgr connected."], dialogFirst ? heardMain : heardDialog);
            Assert.Empty(dialogFirst ? heardDialog : heardMain);
        }
        finally { main.Close(); dialog.Close(); }
    });

    // Review 8, F7: the strip of the latest press closes before the test ends (a dialog that closes). The result is not lost: the strip pressed before it says it, or,
    // when no pressed strip is left, the strip of the active window (here the main window, the only one that is open).

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStripThatClosesBeforeTheEndOfTheTestLeavesTheResultToTheStripThatIsStillOpen(bool mainPressedFirst) => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var gate = new TaskCompletionSource();
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), GatedConnectionTest(state, gate));
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardMain = new List<string>();
        var heardDialog = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip, bool compact)
        {
            strip = new ContextStrip { DataContext = shared, Compact = compact, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1200, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        var main = Make(heardMain, out var mainStrip, false);
        var dialog = Make(heardDialog, out var dialogStrip, true);
        Application.Current.MainWindow = main;
        var closed = false;
        try
        {
            Assert.True(mainStrip.IsLoaded && dialogStrip.IsLoaded);
            if (mainPressedFirst) Step(() => "the press of the main strip", () => Press(TestButton(mainStrip), main));
            Step(() => "the press of the dialog strip", () => Press(TestButton(dialogStrip), dialog));
            // The dialog closes while the test runs.
            dialog.Close();
            closed = true;
            RenderKit.Settle(main);
            Assert.False(dialogStrip.IsLoaded);
            gate.SetResult();
            Step(() => $"the state to read Connected (state {state.ConfigMgr})", () => StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Connected, StaTestHelper.FakeStateWait));
            Step(() => $"the announcement (heard by main {heardMain.Count}, by dialog {heardDialog.Count})", () => StaTestHelper.PumpUntil(() => heardMain.Count > 0, StaTestHelper.FakeStateWait));
            RenderKit.Settle(main);

            Assert.Equal(["ConfigMgr connected."], heardMain);
            Assert.Empty(heardDialog);
        }
        finally { main.Close(); if (!closed) dialog.Close(); Application.Current.MainWindow = null; }
    });

    // Review 9, F4: the active window holds no strip (a window of another kind, as a file dialog or a message box is) and the strip that was pressed has closed:
    // the strip of the main window says the result, as it does when no window of the app is active.

    [Fact]
    public void WhenTheActiveWindowHasNoStripAndNoPressedStripIsLeftTheMainStripSaysTheResult() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var gate = new TaskCompletionSource();
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), GatedConnectionTest(state, gate));
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardMain = new List<string>();
        var heardDialog = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip, bool compact)
        {
            strip = new ContextStrip { DataContext = shared, Compact = compact, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1200, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        var main = Make(heardMain, out _, false);
        var dialog = Make(heardDialog, out var dialogStrip, true);
        Application.Current.MainWindow = main;
        var other = new Window { Width = 400, Height = 200, WindowStyle = WindowStyle.None, Content = new System.Windows.Controls.TextBlock { Text = "A window with no strip" } };
        var closed = false;
        try
        {
            Step(() => "the press of the dialog strip", () => Press(TestButton(dialogStrip), dialog));
            dialog.Close();
            closed = true;
            RenderKit.Show(other);
            other.Activate();
            Step(() => "the window without a strip to be active", () => StaTestHelper.PumpUntil(() => other.IsActive, StaTestHelper.DispatcherStateWait));
            Assert.True(other.IsActive);
            Assert.False(main.IsActive);
            gate.SetResult();
            Step(() => $"the state to read Connected (state {state.ConfigMgr})", () => StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Connected, StaTestHelper.FakeStateWait));
            Step(() => $"the announcement (heard by main {heardMain.Count})", () => StaTestHelper.PumpUntil(() => heardMain.Count > 0, StaTestHelper.FakeStateWait));
            RenderKit.Settle(main);

            Assert.Equal(["ConfigMgr connected."], heardMain);
            Assert.Empty(heardDialog);
        }
        finally { other.Close(); main.Close(); if (!closed) dialog.Close(); Application.Current.MainWindow = null; }
    });

    // Review 10, F4: a strip of another dispatcher thread (a second UI thread) is never read from this thread. The app has one UI thread today; the registry of the strips
    // and the choice of the speaker must not throw when a strip of another thread is in them.

    private static (System.Windows.Threading.Dispatcher Dispatcher, ContextStrip Strip, Window? Window) ForeignStrip(ContextStripViewModel shared, bool show)
    {
        using var ready = new ManualResetEventSlim();
        System.Windows.Threading.Dispatcher? dispatcher = null;
        ContextStrip? strip = null;
        Window? window = null;
        var thread = new Thread(() =>
        {
            dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            strip = new ContextStrip { DataContext = shared, VerticalAlignment = VerticalAlignment.Top };
            if (show)
            {
                window = new Window { Width = 600, Height = 200, WindowStyle = WindowStyle.None, Content = strip };
                window.Show();
            }
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(20)));
        return (dispatcher!, strip!, window);
    }

    private static void StopForeign(System.Windows.Threading.Dispatcher dispatcher, Window? window)
    {
        if (window is not null) dispatcher.Invoke(window.Close);
        dispatcher.InvokeShutdown();
    }

    [Fact]
    public void AStripOfAnotherThreadIsNeverTheOneThatSpeaksAndNeverBreaksTheChoice() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var gate = new TaskCompletionSource();
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), GatedConnectionTest(state, gate));
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardMain = new List<string>();
        var heardDialog = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip, bool compact)
        {
            strip = new ContextStrip { DataContext = shared, Compact = compact, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1200, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        // A window with a strip on another UI thread: its strip is loaded and listens to the same view model.
        var foreign = ForeignStrip(shared, show: true);
        var main = Make(heardMain, out _, false);
        var dialog = Make(heardDialog, out var dialogStrip, true);
        Application.Current.MainWindow = main;
        var other = new Window { Width = 400, Height = 200, WindowStyle = WindowStyle.None, Content = new System.Windows.Controls.TextBlock { Text = "A window with no strip" } };
        var closed = false;
        try
        {
            Step(() => "the press of the dialog strip", () => Press(TestButton(dialogStrip), dialog));
            dialog.Close();
            closed = true;
            RenderKit.Show(other);
            other.Activate();
            Step(() => "the window without a strip to be active", () => StaTestHelper.PumpUntil(() => other.IsActive, StaTestHelper.DispatcherStateWait));
            gate.SetResult();
            Step(() => $"the state to read Connected (state {state.ConfigMgr})", () => StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Connected, StaTestHelper.FakeStateWait));
            Step(() => $"the announcement (heard by main {heardMain.Count})", () => StaTestHelper.PumpUntil(() => heardMain.Count > 0, StaTestHelper.FakeStateWait));
            RenderKit.Settle(main);

            Assert.Equal(["ConfigMgr connected."], heardMain);
            Assert.Empty(heardDialog);
        }
        finally { other.Close(); main.Close(); if (!closed) dialog.Close(); Application.Current.MainWindow = null; StopForeign(foreign.Dispatcher, foreign.Window); }
    });

    [Fact]
    public void ThePressOfAStripOfAnotherThreadIsSkippedWhenTheResultIsTaken() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var shared = new ContextStripViewModel(state, new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => Task.CompletedTask));
        var foreign = ForeignStrip(shared, show: false);
        try
        {
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ContextStripViewModel).GetMethod("NotePress", Private)!.Invoke(shared, [7, foreign.Strip]);
            object?[] args = [7, null];

            // The strip of another thread cannot be read here: no exception, and no strip of that thread is the target.
            var first = (bool)typeof(ContextStripViewModel).GetMethod("TakeAnnouncement", Private)!.Invoke(shared, args)!;

            Assert.True(first);
            Assert.Same(ContextStripViewModel.ActiveStrip, args[1]);

            // The strip hears the event on this thread and says nothing: it reads no window of its thread.
            var heard = new List<string>();
            foreign.Dispatcher.Invoke(() => foreign.Strip.Announced += heard.Add);
            typeof(ContextStrip).GetMethod("Announce", Private)!.Invoke(foreign.Strip, [ContextStripViewModel.ActiveStrip, "ConfigMgr connected."]);
            Assert.Empty(heard);
        }
        finally { StopForeign(foreign.Dispatcher, foreign.Window); }
    });

    // Review 5, N8: a press that says nothing does not leave its strip ready to say the result of a press on another strip.

    [Fact]
    public void APressThatSaysNothingDoesNotMakeItsStripSayTheResultOfAnotherStrip() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardMain = new List<string>();
        var heardDialog = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip, bool compact)
        {
            strip = new ContextStrip { DataContext = shared, Compact = compact, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1200, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        var main = Make(heardMain, out var mainStrip, false);
        var dialog = Make(heardDialog, out var dialogStrip, true);
        try
        {
            // A test of another part runs: the press on the main strip tests nothing and says nothing.
            state.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
            Invoke(TestButton(mainStrip));
            RenderKit.Settle(main);
            Assert.Empty(heardMain);
            state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "ERROR:SITE_DRIVE_FAILED");

            Invoke(TestButton(dialogStrip));
            RenderKit.Settle(dialog);

            Assert.Empty(heardMain);
            Assert.Equal(["ConfigMgr connected."], heardDialog);
        }
        finally { main.Close(); dialog.Close(); }
    });

    // Review 3, D6: the host text has a tip with the whole text. The strip of the main window shows a long host whole; the compact one trims it.

    [Fact]
    public void TheHostTextHasATipAndTheMainStripShowsALongHostWhole() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        settings.ProviderMachine = "configmgr-primary-01.corp.contoso.com";
        var state = new SiteStateService(() => settings, () => true);
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => Task.CompletedTask)), VerticalAlignment = VerticalAlignment.Top };
        var window = new Window { Width = 1400, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
        RenderKit.Show(window);
        try
        {
            var host = RenderKit.ById<TextBlock>(strip, "txtStripHost");
            Assert.Contains("configmgr-primary-01.corp.contoso.com", host.Text);
            Assert.Equal(host.Text, host.ToolTip as string ?? (host.ToolTip as ToolTip)?.Content as string);
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var natural = host.DesiredSize.Width - host.Margin.Left - host.Margin.Right;
            Assert.True(host.ActualWidth + 0.5 >= natural && natural > 200,
                $"The host is trimmed to {host.ActualWidth} px in the main strip.");
            strip.Compact = true;
            RenderKit.Settle(window);
            Assert.True(host.MaxWidth <= ContextStrip.MaximumHostWidth);
            Assert.Equal(host.Text, host.ToolTip as string ?? (host.ToolTip as ToolTip)?.Content as string);
        }
        finally { window.Close(); }
    });

    // Review 4, F10: the strip whose button was pressed announces, with or without an active window (a press by UI Automation, as a screen
    // reader makes it, comes with no active window). A strip of another window stays silent.

    [Fact]
    public void OnlyTheStripThatWasPressedAnnouncesAndItDoesNotNeedAnActiveWindow() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var reconnector = new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        var shared = new ContextStripViewModel(state, reconnector);
        var heardBehind = new List<string>();
        var heardFront = new List<string>();
        Window Make(List<string> heard, out ContextStrip strip)
        {
            strip = new ContextStrip { DataContext = shared, VerticalAlignment = VerticalAlignment.Top };
            strip.Announced += heard.Add;
            var window = new Window { Width = 1024, Height = 300, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            return window;
        }
        var behind = Make(heardBehind, out _);
        var front = Make(heardFront, out var frontStrip);
        try
        {
            // No window is activated: both stand beside the screen.
            Assert.False(front.IsActive);
            Invoke(TestButton(frontStrip));
            RenderKit.Settle(front);

            Assert.Empty(heardBehind);
            Assert.Equal(["ConfigMgr connected."], heardFront);
        }
        finally { front.Close(); behind.Close(); }
    });

    [Fact]
    public void TheOtherSystemsAreNotButtons() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            var buttons = RenderKit.Descendants(p.Strip).OfType<Button>().Select(AutomationProperties.GetAutomationId).OrderBy(b => b, StringComparer.Ordinal).ToList();
            Assert.Equal(["btnContextConnections", TestButtonId], buttons);
        });

    [Fact]
    public void NoTestButtonWhenConfigMgrIsNotInUse()
    {
        RenderKit.WithApplication(ApplicationTheme.Light, () =>
        {
            Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
            var settings = Settings();
            settings.Systems.ConfigMgr = false;
            var state = new SiteStateService(() => settings, () => true);
            var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, new ConfigMgrReconnector(state, new FailureLogThrottle(state), _ => Task.CompletedTask)) };
            var window = new Window { Width = 1024, Height = 720, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            try { Assert.DoesNotContain(RenderKit.Descendants(strip).OfType<Button>(), b => AutomationProperties.GetAutomationId(b) == TestButtonId); }
            finally { window.Close(); }
        });
    }
}
