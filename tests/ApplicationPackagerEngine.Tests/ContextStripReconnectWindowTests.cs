using System.Windows;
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
        var reconnector = new ConfigMgrReconnector(state, _ => { runs.Add(runs.Count + 1); return test(state); });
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

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheStatusShowsTestingWhileATestRunsAndASecondPressStartsNoSecondTest(ApplicationTheme theme)
    {
        var gate = new TaskCompletionSource();
        With(theme,
            s =>
            {
                s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
                return gate.Task.ContinueWith(_ => s.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer."));
            },
            p =>
            {
                var button = TestButton(p.Strip);
                Invoke(button);
                RenderKit.Settle(p.Window);
                Assert.Contains("ConfigMgr testing", TextsOf(p.Strip));
                Invoke(TestButton(p.Strip));
                Assert.Single(p.Runs);

                gate.SetResult();
                StaTestHelper.PumpUntil(() => p.State.ConfigMgr == ConfigMgrConnectionState.Failed, TimeSpan.FromSeconds(10));
                RenderKit.Settle(p.Window);
                Assert.Contains("ConfigMgr connection failed", TextsOf(p.Strip));
                Assert.Same(button, TestButton(p.Strip));
            });
    }

    [Fact]
    public void ALongTipWrapsInABoxOfLimitedWidthAndNamesTheSiteAndTheReason() => With(ApplicationTheme.Light, Connected,
        p =>
        {
            var button = TestButton(p.Strip);
            var tip = Assert.IsType<ToolTip>(button.ToolTip);
            tip.PlacementTarget = button;
            RenderKit.Settle(p.Window);
            var text = Assert.IsType<string>(tip.Content);
            Assert.StartsWith("Tests ", text);
            Assert.Contains("site MCM", text);
            Assert.Contains("The site did not answer.", text);

            // The content is a wrapping block with a maximum width, so that a long tip is not one line across the screen.
            var block = Assert.IsType<TextBlock>(tip.ContentTemplate.LoadContent());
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
        var reconnector = new ConfigMgrReconnector(state, _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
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
            DataContext = new ContextStripViewModel(app, new ConfigMgrReconnector(app, _ => Task.CompletedTask)), Compact = true, VerticalAlignment = VerticalAlignment.Top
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
            Assert.Equal(43, border.ActualHeight);
            Assert.Equal(width, window.ActualWidth);
            // Review 4, F9: the site text has a tip with the host, whole, for the case that the strip trims or hides the host.
            var siteText = RenderKit.ById<TextBlock>(strip, "txtStripSite");
            Assert.Contains("configmgr-primary-01.corp.contoso.com", siteText.ToolTip as string ?? "");
            // Review 4, F8: a wide dialog shows the long host whole. Review 5, N10: a host shows with 80 px or more, else it is hidden.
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

    // Review 5, N9: in the main window the strip is the header of the navigation view: a pane of 216 px and a margin of 24 px on both sides take
    // 264 px of the window. The strip gets what is left. It keeps its one line of 51 px where it fits (1200 px and wider), and below that the
    // signals go to a second line and the strip grows with them: nothing is cut off. The host shows only with 80 px or more.

    public static IEnumerable<object[]> MainStripCases()
    {
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            foreach (var width in new[] { 900.0, 1024.0, 1200.0, 1370.0 })
                foreach (var configured in new[] { true, false })
                    yield return [theme, width, configured];
    }

    [Theory]
    [MemberData(nameof(MainStripCases))]
    public void TheMainStripInTheNavigationHeaderLosesNothingAtEveryWidth(ApplicationTheme theme, double width, bool configured) => RenderKit.WithApplication(theme, () =>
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
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(app, new ConfigMgrReconnector(app, _ => Task.CompletedTask)), VerticalAlignment = VerticalAlignment.Top };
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
            Assert.True(border.ActualHeight >= 51);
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
                Assert.Equal(51, border.ActualHeight);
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

    // Review 5, N8: a press that says nothing does not leave its strip ready to say the result of a press on another strip.

    [Fact]
    public void APressThatSaysNothingDoesNotMakeItsStripSayTheResultOfAnotherStrip() => RenderKit.WithApplication(ApplicationTheme.Light, () =>
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(ApplicationTheme.Light));
        var settings = Settings();
        var state = new SiteStateService(() => settings, () => true);
        var reconnector = new ConfigMgrReconnector(state, _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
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
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, new ConfigMgrReconnector(state, _ => Task.CompletedTask)), VerticalAlignment = VerticalAlignment.Top };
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
        var reconnector = new ConfigMgrReconnector(state, _ => { state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected); return Task.CompletedTask; });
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
            var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, new ConfigMgrReconnector(state, _ => Task.CompletedTask)) };
            var window = new Window { Width = 1024, Height = 720, WindowStyle = WindowStyle.None, Content = strip };
            RenderKit.Show(window);
            try { Assert.DoesNotContain(RenderKit.Descendants(strip).OfType<Button>(), b => AutomationProperties.GetAutomationId(b) == TestButtonId); }
            finally { window.Close(); }
        });
    }
}
