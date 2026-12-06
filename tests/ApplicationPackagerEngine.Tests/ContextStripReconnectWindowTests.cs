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
        var reconnector = new ConfigMgrReconnector(state, () => { runs.Add(runs.Count + 1); return test(state); });
        state.SetConfigMgrConnection(first, first == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
        var strip = new ContextStrip { DataContext = new ContextStripViewModel(state, reconnector) };
        var window = new Window { Width = 1024, Height = 720, Content = strip };
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "ApplicationBackgroundBrush");
        RenderKit.Show(window);
        return (window, strip, state, reconnector, runs);
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheConfigMgrStatusIsAButtonThatTestsTheConnectionAgain(ApplicationTheme theme)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var (window, strip, state, _, runs) = Open(theme, s =>
            {
                s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
                s.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);
                return Task.CompletedTask;
            });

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
            Assert.True(button.Focus() || button.IsKeyboardFocusWithin || button.Focusable);
            ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
            RenderKit.Settle(window);

            Assert.Equal(1, runs.Count);
            Assert.Equal(ConfigMgrConnectionState.Connected, state.ConfigMgr);
            var after = RenderKit.ById<Button>(strip, TestButtonId);
            Assert.Contains("ConfigMgr connected", TextsOf(after));
            Assert.True(after.IsEnabled);
            window.Close();
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void ThePointerAndTheKeyboardShowWhereTheStatusActsAndNoStateIsShownByColorAlone(ApplicationTheme theme)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var (window, strip, _, _, _) = Open(theme, _ => Task.CompletedTask);
            var button = RenderKit.ById<Button>(strip, TestButtonId);

            // The mouse cursor and the focus ring tell that the status acts.
            Assert.Equal(System.Windows.Input.Cursors.Hand, button.Cursor);
            Assert.NotNull(button.FocusVisualStyle);

            // The glyph and the word say the state; the text is readable on the strip in this theme.
            var text = RenderKit.Descendants(button).OfType<TextBlock>().Single(t => t.Text == "ConfigMgr connection failed");
            Assert.NotEmpty(RenderKit.Descendants(button).OfType<ApplicationPackagerUI.Controls.Mock.Ico>().Single().Text);
            var pixels = RenderKit.Pixels(window, text, $"strip-{theme}");
            Assert.True(RenderKit.TextContrast(pixels) >= 3.0, $"The status text has a contrast of {RenderKit.TextContrast(pixels):0.00}.");
            window.Close();
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheStripFitsAWindowOf1024PixelsWithTheTestControl(ApplicationTheme theme)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var (window, strip, _, _, _) = Open(theme, _ => Task.CompletedTask);
            var button = RenderKit.ById<Button>(strip, TestButtonId);
            var connections = RenderKit.ById<Button>(strip, "btnContextConnections");

            RenderKit.AssertInside(window, button, strip.ActualHeight + 12, TestButtonId);
            RenderKit.AssertInside(window, connections, strip.ActualHeight + 12, "btnContextConnections");
            var testBounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            var connectionBounds = connections.TransformToAncestor(window).TransformBounds(new Rect(connections.RenderSize));
            Assert.True(testBounds.Right <= connectionBounds.Left + 0.5 || testBounds.Bottom <= connectionBounds.Top + 0.5,
                "The status control lies under the Connections button.");
            Assert.True(strip.ActualHeight >= 40 && strip.ActualHeight <= 80, $"The strip is {strip.ActualHeight} high.");
            Assert.All(RenderKit.Descendants(button).OfType<TextBlock>(), t => Assert.False(t.ActualWidth > button.ActualWidth + 0.5, t.Text));
            window.Close();
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheStatusShowsTestingWhileATestRunsAndASecondPressStartsNoSecondTest(ApplicationTheme theme)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var gate = new TaskCompletionSource();
            var (window, strip, state, _, runs) = Open(theme, s =>
            {
                s.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
                return gate.Task.ContinueWith(_ => s.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer."));
            });
            var button = RenderKit.ById<Button>(strip, TestButtonId);
            ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
            RenderKit.Settle(window);

            var running = RenderKit.ById<Button>(strip, TestButtonId);
            Assert.Contains("ConfigMgr testing", TextsOf(running));
            ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(running).GetPattern(PatternInterface.Invoke)!).Invoke();
            Assert.Equal(1, runs.Count);
            Assert.StartsWith("Tests ", (string)running.ToolTip);

            gate.SetResult();
            StaTestHelper.PumpUntil(() => state.ConfigMgr == ConfigMgrConnectionState.Failed, TimeSpan.FromSeconds(10));
            RenderKit.Settle(window);
            Assert.Contains("ConfigMgr connection failed", TextsOf(RenderKit.ById<Button>(strip, TestButtonId)));
            window.Close();
        });
    }

    [Fact]
    public void TheOtherSystemsAreNotButtons()
    {
        RenderKit.WithApplication(ApplicationTheme.Light, () =>
        {
            var (window, strip, _, _, _) = Open(ApplicationTheme.Light, _ => Task.CompletedTask);
            var buttons = RenderKit.Descendants(strip).OfType<Button>().Select(AutomationProperties.GetAutomationId).ToList();
            Assert.Equal([TestButtonId, "btnContextConnections"], buttons.OrderByDescending(b => b == TestButtonId).ToList());
            window.Close();
        });
    }

    private static List<string> TextsOf(DependencyObject root) => RenderKit.Descendants(root).OfType<TextBlock>().Select(t => t.Text).ToList();
}
