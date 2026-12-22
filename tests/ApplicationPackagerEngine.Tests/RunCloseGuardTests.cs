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

        Assert.Contains("RunChildProcesses.KillAll();", exit);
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
