using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>The main window asks before it closes during a run (B3-5). It asks once, and only when a run is in progress.</summary>
public sealed class RunCloseGuardTests
{
    [Fact]
    public void TheAppEndsTheChildrenOfARunWhenItExitsAfterAShutdownThatCannotBeCancelled()
    {
        var root = ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot();
        var app = File.ReadAllText(Path.Combine(root, "src", "ApplicationPackagerUI", "App.xaml.cs"));
        var exit = app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..];

        Assert.Contains("RunChildProcesses.KillAllAndRefuseNew();", exit);
    }

    [Fact]
    public void AShutdownThatCannotBeRefusedAsksNothingAndLetsTheCloseGoOn()
    {
        var asked = 0;

        Assert.True(RunCloseGuard.MayClose(true, shutdownForced: true, (_, _) => { asked++; return false; }));
        Assert.Equal(0, asked);
        Assert.False(RunCloseGuard.MayClose(true, shutdownForced: false, (_, _) => { asked++; return false; }));
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheUpdateThatClosesTheAppAsksTheGuardForAShutdownThatCannotBeRefused()
    {
        var root = ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot();
        var coordinator = File.ReadAllText(Path.Combine(root, "src", "ApplicationPackagerUI", "Services", "UpdateCoordinator.cs"));
        var window = File.ReadAllText(Path.Combine(root, "src", "ApplicationPackagerUI", "Views", "Windows", "MainWindow.xaml.cs"));

        Assert.DoesNotContain("Application.Current.Shutdown()", coordinator);
        Assert.Contains("RunCloseGuard.ForceShutdown", coordinator);
        Assert.Contains("RunCloseGuard.ShutdownForced", window);
    }

    [Fact]
    public void AfterTheExitSweepAChildThatIsTrackedLaterIsEndedAtOnce()
    {
        var root = ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot();
        var app = File.ReadAllText(Path.Combine(root, "src", "ApplicationPackagerUI", "App.xaml.cs"));

        Assert.Contains("RunChildProcesses.KillAllAndRefuseNew();", app);
    }

    [Fact]
    public void AGridLoadThatALaterLoadOrASiteSwitchPassedIsStale()
    {
        Assert.False(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.LoadIsStale(3, 3, "a", "a"));
        Assert.True(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.LoadIsStale(3, 4, "a", "a"));
        Assert.True(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.LoadIsStale(3, 3, "a", "b"));
        Assert.True(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.LoadIsStale(3, 3, null, "b"));
        Assert.False(ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.LoadIsStale(3, 3, null, null));
    }

    [Fact]
    public void TheSelectionIsRestoredAfterTheLastWaitOfTheGridLoad()
    {
        var root = ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot();
        var source = File.ReadAllText(Path.Combine(root, "src", "ApplicationPackagerUI", "ViewModels", "Pages", "PackagesViewModel.cs"));
        var core = source[source.IndexOf("private async Task LoadPackagersCoreAsync", StringComparison.Ordinal)..];
        var read = core.IndexOf("await Task.Run(() => results.Select(p => ReadStoredState", StringComparison.Ordinal);
        var restore = core.IndexOf("var gone = SelectionKeeper.Restore(", StringComparison.Ordinal);

        Assert.True(read > 0 && restore > read, "The selection is read before the background read ends.");
    }

    [Fact]
    public void WithNoRunTheWindowClosesAndNothingIsAsked()
    {
        var asked = 0;

        var mayClose = RunCloseGuard.MayClose(false, (_, _) => { asked++; return false; });

        Assert.True(mayClose);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void DuringARunTheWindowStaysOpenUntilTheOperatorAnswersYes()
    {
        var questions = new List<(string Title, string Message)>();

        Assert.False(RunCloseGuard.MayClose(true, (title, message) => { questions.Add((title, message)); return false; }));
        Assert.True(RunCloseGuard.MayClose(true, (title, message) => { questions.Add((title, message)); return true; }));

        Assert.Equal(2, questions.Count);
        Assert.All(questions, q =>
        {
            Assert.Equal("Close While Running", q.Title);
            Assert.Equal(RunCloseGuard.Message, q.Message);
        });
    }

    [Fact]
    public void TheQuestionIsShortAndNamesTheRiskAndTheChoice()
    {
        Assert.Contains("the run stops", RunCloseGuard.Message);
        Assert.Contains("a publish can stay unfinished", RunCloseGuard.Message);
        Assert.EndsWith("Do you want to close anyway?", RunCloseGuard.Message);
        Assert.All(RunCloseGuard.Message.Split(['.', '?', '\n'], StringSplitOptions.RemoveEmptyEntries),
            sentence => Assert.True(sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 20, sentence));
    }
}
