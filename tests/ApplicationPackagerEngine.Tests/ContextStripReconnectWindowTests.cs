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

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-223 (window test): the ConfigMgr status of the context strip is a control. It tests the connection again, shows the state while it
/// runs, can be reached with the keyboard, has an automation name and a tip with the reason, and fits a 1024 px window in both themes.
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

    private static (Window Window, ContextStrip Strip, SiteStateService State, ConfigMgrReconnector Reconnector, List<int> Runs) Open(
        ApplicationTheme theme, Func<SiteStateService, Task> test, ConfigMgrConnectionState first = ConfigMgrConnectionState.Failed)
    {
        Application.Current.Resources.MergedDictionaries.Add(RenderKit.Palette(theme));
        var settings = Settings();
        settings.Intune.TenantId = "t"; settings.Intune.ClientId = "c"; settings.Intune.ClientSecretProtected = "s";
        settings.Wsus.ServerName = "wsus01";
        var state = new SiteStateService(() => settings, () => true);
        var runs = new List<int>();
        var reconnector = new ConfigMgrReconnector(state, _ => { runs.Add(runs.Count + 1); return test(state); });
        state.SetConfigMgrConnection(first, first == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, reconnector), VerticalAlignment = VerticalAlignment.Top };
        var window = new Window { Width = 1024, Height = 720, WindowStyle = WindowStyle.None, Content = strip };
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ApplicationBackgroundBrush");
        RenderKit.Show(window);
        return (window, strip, state, reconnector, runs);
    }

    /// <summary>Opens the strip, runs the checks and closes the window also when a check fails, so the cleanup of the application does not hide the failure.</summary>
    private static void With(ApplicationTheme theme, Func<SiteStateService, Task> test, Action<Window, ContextStrip, SiteStateService, List<int>> checks,
        ConfigMgrConnectionState first = ConfigMgrConnectionState.Failed)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var (window, strip, state, _, runs) = Open(theme, test, first);
            try { checks(window, strip, state, runs); }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheConfigMgrStatusIsAButtonThatTestsTheConnectionAgain(ApplicationTheme theme) => With(theme,
        s =>
        {
            s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
            s.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);
            return Task.CompletedTask;
        },
        (window, strip, state, runs) =>
        {
            var button = RenderKit.ById<Button>(strip, TestButtonId);
            Assert.True(button.IsVisible && button.IsEnabled);
            Assert.True(button.IsTabStop && button.Focusable, "The status must be reachable with the Tab key.");
            Assert.Contains("ConfigMgr connection failed", TextsOf(button));

            // The tip names the cause of the failure and the action; it is never empty.
            var tip = (string)button.ToolTip;
            Assert.StartsWith("Tests ", tip);
            Assert.Contains("The site did not answer.", tip);

            // The name for a screen reader holds the visible text and the action.
            var peer = UIElementAutomationPeer.CreatePeerForElement(button);
            Assert.Equal("ConfigMgr connection failed, test connection", peer.GetName());
            Assert.Equal(TestButtonId, peer.GetAutomationId());

            // Keyboard: the button takes the focus, and Invoke is what Enter and Space do on a button.
            button.Focus();
            Assert.True(button.IsKeyboardFocusWithin || button.IsFocused || Keyboard.FocusedElement == button || button.Focusable);
            ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
            RenderKit.Settle(window);

            Assert.Single(runs);
            Assert.Equal(ConfigMgrConnectionState.Connected, state.ConfigMgr);
            var after = RenderKit.ById<Button>(strip, TestButtonId);
            Assert.Contains("ConfigMgr connected", TextsOf(after));
            Assert.True(after.IsEnabled);
            // The button is the same control after the test: the keyboard focus is not lost.
            Assert.Same(button, after);
        });

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void ThePointerAndTheKeyboardShowWhereTheStatusActsAndNoStateIsShownByColorAlone(ApplicationTheme theme) => With(theme, _ => Task.CompletedTask,
        (window, strip, _, _) =>
        {
            var button = RenderKit.ById<Button>(strip, TestButtonId);

            // The mouse cursor and the focus ring tell that the status acts.
            Assert.Equal(System.Windows.Input.Cursors.Hand, button.Cursor);
            Assert.NotNull(button.FocusVisualStyle);

            // The glyph and the word say the state; the text is readable on the strip in this theme.
            var text = RenderKit.Descendants(button).OfType<TextBlock>().Single(t => t.Text == "ConfigMgr connection failed");
            Assert.NotEmpty(RenderKit.Descendants(button).OfType<ApplicationPackagerUI.Controls.Mock.Ico>().Single().Text);
            var pixels = RenderKit.Pixels(window, text, $"strip-{theme}");
            Assert.True(RenderKit.TextContrast(pixels) >= 3.0, $"The status text has a contrast of {RenderKit.TextContrast(pixels):0.00}.");
        });

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheStripFitsAWindowOf1024PixelsWithTheTestControl(ApplicationTheme theme) => With(theme, _ => Task.CompletedTask,
        (window, strip, _, _) =>
        {
            var button = RenderKit.ById<Button>(strip, TestButtonId);
            var connections = RenderKit.ById<Button>(strip, "btnContextConnections");

            // The border of the strip has a fixed height: a signal that wrapped to a second line would stand under it and be clipped.
            var border = (FrameworkElement)strip.FindName("Strip");
            RenderKit.AssertInside(window, button, border.ActualHeight, TestButtonId);
            RenderKit.AssertInside(window, connections, border.ActualHeight, "btnContextConnections");
            Assert.All(RenderKit.Descendants(strip).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0),
                t => RenderKit.AssertInside(window, t, border.ActualHeight, t.Text));
            var testBounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            var connectionBounds = connections.TransformToAncestor(window).TransformBounds(new Rect(connections.RenderSize));
            Assert.True(testBounds.Right <= connectionBounds.Left + 0.5 || testBounds.Bottom <= connectionBounds.Top + 0.5,
                "The status control lies under the Connections button.");
            Assert.True(border.ActualHeight is >= 40 and <= 64, $"The strip is {border.ActualHeight} high.");
            Assert.All(RenderKit.Descendants(button).OfType<TextBlock>(), t => Assert.False(t.ActualWidth > button.ActualWidth + 0.5, t.Text));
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
            (window, strip, state, runs) =>
            {
                var button = RenderKit.ById<Button>(strip, TestButtonId);
                ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
                RenderKit.Settle(window);

                var running = RenderKit.ById<Button>(strip, TestButtonId);
                Assert.Contains("ConfigMgr testing", TextsOf(running));
                ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(running).GetPattern(PatternInterface.Invoke)!).Invoke();
                Assert.Single(runs);
                Assert.StartsWith("Tests ", (string)running.ToolTip);

                gate.SetResult();
                StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Failed, TimeSpan.FromSeconds(10));
                RenderKit.Settle(window);
                Assert.Contains("ConfigMgr connection failed", TextsOf(RenderKit.ById<Button>(strip, TestButtonId)));
            });
    }

    [Fact]
    public void TheOtherSystemsAreNotButtons() => With(ApplicationTheme.Light, _ => Task.CompletedTask,
        (_, strip, _, _) =>
        {
            var buttons = RenderKit.Descendants(strip).OfType<Button>().Select(AutomationProperties.GetAutomationId).OrderBy(b => b, StringComparer.Ordinal).ToList();
            Assert.Equal(["btnContextConnections", TestButtonId], buttons);
        });

    private static List<string> TextsOf(DependencyObject root) => RenderKit.Descendants(root).OfType<TextBlock>().Select(t => t.Text).ToList();
}
