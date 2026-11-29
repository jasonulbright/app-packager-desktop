using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Setup drops no typed value without asking, by any way out of the window.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SetupUnsavedEntriesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-setup-unsaved-" + Guid.NewGuid().ToString("N"));
    private readonly string? _saved = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public SetupUnsavedEntriesTests()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Directory.CreateDirectory(AppDataPaths.Root);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _saved);
        TestCleanup.DeleteDirectory(_root);
    }

    private sealed class Host : IPublishActionHost, ISettingsReload
    {
        public void RefreshPublishActionState() { }
        public void AppendLog(string message) { }
        public void ReloadFromStore() { }
    }

    private static SetupWindowViewModel Model() => new(new SettingsService(), new Host(), new Host());

    private string Typed => Path.Combine(_root, "typed");

    [Theory]
    [InlineData("SiteCode")]
    [InlineData("ProviderMachine")]
    [InlineData("FileShareRoot")]
    [InlineData("DownloadRoot")]
    [InlineData("IntuneTenantId")]
    [InlineData("IntuneClientId")]
    [InlineData("IntuneClientSecret")]
    [InlineData("WsusServerName")]
    [InlineData("WsusPort")]
    public void EveryTypedFieldMakesTheWindowUnsavedUntilItIsChangedBack(string field)
    {
        using var scope = SiteContext.Scope(null, _root);
        var model = Model();
        Assert.False(model.HasUnsavedEntries);
        var property = typeof(SetupWindowViewModel).GetProperty(field)!;
        var before = (string)property.GetValue(model)!;

        property.SetValue(model, before + "9");
        Assert.True(model.HasUnsavedEntries);
        property.SetValue(model, before);
        Assert.False(model.HasUnsavedEntries);
    }

    [Theory]
    [InlineData("UseConfigMgr")]
    [InlineData("UseIntune")]
    [InlineData("UseWsus")]
    [InlineData("WsusUseSsl")]
    public void AChangedBoxMakesTheWindowUnsaved(string field)
    {
        using var scope = SiteContext.Scope(null, _root);
        var model = Model();
        var property = typeof(SetupWindowViewModel).GetProperty(field)!;
        property.SetValue(model, !(bool)property.GetValue(model)!);
        Assert.True(model.HasUnsavedEntries);
    }

    [Fact]
    public void SaveLeavesNothingUnsaved()
    {
        using var scope = SiteContext.Scope(null, _root);
        var model = Model();
        model.DownloadRoot = Typed;
        model.SaveCommand.Execute(null);
        Assert.False(model.HasUnsavedEntries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASkipWithUnsavedEntriesWritesNothingUntilTheyAreDiscarded(bool discard)
    {
        using var scope = SiteContext.Scope(null, _root);
        var model = Model();
        model.DontShowAgain = true;
        model.DownloadRoot = Typed;

        model.SkipCommand.Execute(null);
        Assert.False(new SettingsService().Load().FirstRunCompleted);

        if (discard) model.DiscardEntries();
        else model.KeepEntries();

        Assert.Equal(discard, new SettingsService().Load().FirstRunCompleted);
        Assert.NotEqual(Typed, new SettingsService().Load().DownloadRoot);
        Assert.Equal(!discard, model.HasUnsavedEntries);
    }

    [Fact]
    public void AValueThatSaveCannotStoreIsNamedAndStaysUnsaved()
    {
        using var scope = SiteContext.Scope(null, _root);
        var model = Model();
        model.UseWsus = true;
        model.WsusPort = "70000";
        model.UseIntune = false;
        model.IntuneTenantId = "contoso.onmicrosoft.com";

        Assert.Equal(["the WSUS port, which must be a number from 1 to 65535", "the Intune values, because Intune is not selected"],
            model.ValuesSaveCannotStore());
        model.SaveCommand.Execute(null);

        Assert.True(model.HasUnsavedEntries);
        Assert.Equal("contoso.onmicrosoft.com", model.IntuneTenantId);
    }

    [Theory]
    [InlineData(WorkbenchUnsavedAnswer.Discard)]
    [InlineData(WorkbenchUnsavedAnswer.Cancel)]
    public void TheSaveButtonAsksAboutAValueItCannotStore(WorkbenchUnsavedAnswer answer) => InSetupDialog((window, model) =>
    {
        var asked = new List<string>();
        window.AskUnsaved = message => { asked.Add(message); return Task.FromResult(answer); };
        model.UseWsus = true;
        model.NextCommand.Execute(null);
        model.DownloadRoot = Typed;
        model.WsusPort = "abc";

        model.SaveCommand.Execute(null);
        StaTestHelper.Flush();
        StaTestHelper.Flush();

        Assert.Contains("Save cannot store the WSUS port", Assert.Single(asked));
        Assert.Equal(answer == WorkbenchUnsavedAnswer.Cancel, window.IsVisible);
    }, result =>
    {
        // What Save could store is stored, and the caller applies it.
        Assert.Equal(Typed, new SettingsService().Load().DownloadRoot);
        if (answer == WorkbenchUnsavedAnswer.Discard) Assert.True(result);
    });

    [Fact]
    public void AfterASaveThatDroppedAValueTheWindowComparesWithWhatTheFileHolds() => InSetupDialog((window, model) =>
    {
        var asked = 0;
        window.AskUnsaved = _ => { asked++; return Task.FromResult(WorkbenchUnsavedAnswer.Cancel); };
        model.UseWsus = true;
        model.NextCommand.Execute(null);
        var before = model.DownloadRoot;
        var port = model.WsusPort;
        model.DownloadRoot = Typed;
        model.WsusPort = "abc";
        model.SaveCommand.Execute(null);
        StaTestHelper.Flush();
        StaTestHelper.Flush();

        // The file holds the new download root, so the old one in the box is a change again.
        model.DownloadRoot = before;
        model.WsusPort = port;
        Assert.True(model.HasUnsavedEntries);
        model.DownloadRoot = Typed;
        Assert.False(model.HasUnsavedEntries);

        Leave(window, "close");

        Assert.Equal(1, asked);
        Assert.False(window.IsVisible);
    }, result => Assert.True(result));

    [Fact]
    public void AWriteThatFailsInTheQuestionReachesTheErrorHandlerAndKeepsTheWindow() => InSetupDialog((window, model) =>
    {
        var errors = new List<Exception>();
        DispatcherUnhandledExceptionEventHandler handler = (_, e) => { errors.Add(e.Exception); e.Handled = true; };
        window.Dispatcher.UnhandledException += handler;
        File.WriteAllText(SettingsService.SettingsPath, "{}");
        File.SetAttributes(SettingsService.SettingsPath, FileAttributes.ReadOnly);
        try
        {
            window.AskUnsaved = _ => Task.FromResult(WorkbenchUnsavedAnswer.Save);
            TypeThenGoTo(window, model, 2);

            Leave(window, "close");

            var shown = Assert.IsType<IOException>(Assert.Single(errors));
            Assert.StartsWith("The settings were not saved. ", shown.Message);
            Assert.Contains(SettingsService.SettingsPath, shown.Message);
            Assert.True(window.IsVisible);
            Assert.Equal(Typed, model.DownloadRoot);
        }
        finally
        {
            File.SetAttributes(SettingsService.SettingsPath, FileAttributes.Normal);
            window.Dispatcher.UnhandledException -= handler;
        }
    }, _ => { });

    /// <summary>Runs <paramref name="steps"/> in a Setup dialog that is open. A window that the steps leave open is closed with Discard.</summary>
    private void InSetupDialog(Action<SetupWindow, SetupWindowViewModel> steps, Action<bool?> after,
        ApplicationTheme theme = ApplicationTheme.Light)
    {
        RenderKit.WithApplication(theme, () =>
        {
            using var scope = SiteContext.Scope(null, _root);
            var model = Model();
            var window = new SetupWindow(model) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowInTaskbar = false };
            Exception? failure = null;
            var closed = false;
            window.Closed += (_, _) => closed = true;
            window.ContentRendered += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                try { steps(window, model); }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    if (!closed)
                    {
                        window.AskUnsaved = _ => Task.FromResult(WorkbenchUnsavedAnswer.Discard);
                        window.Close();
                    }
                }
            });
            var result = window.ShowDialog();
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            after(result);
        });
    }

    private static void Leave(SetupWindow window, string route)
    {
        switch (route)
        {
            case "skip":
                var skip = RenderKit.ById<System.Windows.Controls.Button>((FrameworkElement)window.Content, "btnSetupSkip");
                typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(skip, null);
                break;
            case "escape":
                // The Escape key reaches the cancel button of the window through the access keys.
                AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "\u001b", false);
                break;
            // The close button of the title bar and Alt+F4 both close the window.
            default:
                window.Close();
                break;
        }
        StaTestHelper.Flush();
        StaTestHelper.Flush();
    }

    public static TheoryData<string, int> Routes()
    {
        var data = new TheoryData<string, int>();
        foreach (var route in new[] { "skip", "escape", "close" })
            foreach (var step in new[] { 1, 2 }) data.Add(route, step);
        return data;
    }

    /// <summary>Types on the second step, then goes to <paramref name="step"/>: step one is reached with Back.</summary>
    private void TypeThenGoTo(SetupWindow window, SetupWindowViewModel model, int step)
    {
        model.NextCommand.Execute(null);
        model.DownloadRoot = Typed;
        if (step == 1) model.BackCommand.Execute(null);
        RenderKit.Settle(window);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void CancelKeepsTheWindowAndTheTypedValue(string route, int step) => InSetupDialog((window, model) =>
    {
        var asked = new List<string>();
        window.AskUnsaved = message => { asked.Add(message); return Task.FromResult(WorkbenchUnsavedAnswer.Cancel); };
        TypeThenGoTo(window, model, step);

        Leave(window, route);

        Assert.Equal([SetupWindow.UnsavedMessage], asked);
        Assert.True(window.IsVisible);
        Assert.Equal(Typed, model.DownloadRoot);
        // A second try asks again.
        Leave(window, route);
        Assert.Equal(2, asked.Count);
        Assert.True(window.IsVisible);
    }, _ => { });

    [Theory]
    [MemberData(nameof(Routes))]
    public void SaveWritesTheTypedValueAndCloses(string route, int step) => InSetupDialog((window, model) =>
    {
        var asked = 0;
        window.AskUnsaved = _ => { asked++; return Task.FromResult(WorkbenchUnsavedAnswer.Save); };
        TypeThenGoTo(window, model, step);

        Leave(window, route);

        Assert.Equal(1, asked);
        Assert.False(window.IsVisible);
    }, result =>
    {
        Assert.True(result);
        Assert.Equal(Typed, new SettingsService().Load().DownloadRoot);
    });

    [Theory]
    [MemberData(nameof(Routes))]
    public void DiscardClosesAndWritesNothing(string route, int step) => InSetupDialog((window, model) =>
    {
        var asked = 0;
        window.AskUnsaved = _ => { asked++; return Task.FromResult(WorkbenchUnsavedAnswer.Discard); };
        TypeThenGoTo(window, model, step);

        Leave(window, route);

        Assert.Equal(1, asked);
        Assert.False(window.IsVisible);
    }, result =>
    {
        Assert.NotEqual(true, result);
        Assert.NotEqual(Typed, new SettingsService().Load().DownloadRoot);
    });

    [Theory]
    [MemberData(nameof(Routes))]
    public void AWindowWithNothingTypedClosesWithNoQuestion(string route, int step) => InSetupDialog((window, model) =>
    {
        var asked = 0;
        window.AskUnsaved = _ => { asked++; return Task.FromResult(WorkbenchUnsavedAnswer.Cancel); };
        if (step == 2) model.NextCommand.Execute(null);
        RenderKit.Settle(window);

        Leave(window, route);

        Assert.Equal(0, asked);
        Assert.False(window.IsVisible);
    }, result => Assert.NotEqual(true, result));

    [Fact]
    public void ThePointerReachesTheCloseButtonOfTheTitleBar() => InSetupDialog((window, _) =>
    {
        RenderKit.Settle(window);
        var content = (FrameworkElement)window.Content;

        // The close button stands in the upper right corner of the window.
        var hit = content.InputHitTest(new System.Windows.Point(content.ActualWidth - 20, 15)) as DependencyObject;

        while (hit is not null and not TitleBar) hit = System.Windows.Media.VisualTreeHelper.GetParent(hit);
        Assert.NotNull(hit);
    }, _ => { });

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheQuestionShowsInSetupAndEscapeAnswersCancel(ApplicationTheme theme) => InSetupDialog((window, model) =>
    {
        TypeThenGoTo(window, model, 2);

        Leave(window, "close");

        var host = (ContentDialogHost)window.FindName("SetupDialogHost");
        StaTestHelper.PumpUntil(() => Descendant<ContentDialog>(host) is not null);
        var dialog = Descendant<ContentDialog>(host)!;
        Assert.Equal("Unsaved Changes", dialog.Title);
        Assert.Equal(("Save", "Discard", "Cancel"), (dialog.PrimaryButtonText, dialog.SecondaryButtonText, dialog.CloseButtonText));

        window.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        });
        StaTestHelper.PumpUntil(() => Descendant<ContentDialog>(host) is null);

        Assert.True(window.IsVisible);
        Assert.True(model.HasUnsavedEntries);
    }, _ => { }, theme);

    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (Descendant<T>(child) is { } inner) return inner;
        }
        return null;
    }
}
