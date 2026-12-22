using System.Reflection;
using ApplicationPackagerEngine.Services.Logging;
using ApplicationPackagerUI.Helpers;

namespace ApplicationPackagerEngine.Tests;

/// <summary>The box of an error that nothing handled gives the reason and the log file. The stack trace goes to the log.</summary>
public sealed class UnhandledErrorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "apd-unhandled-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestCleanup.DeleteDirectory(_folder);

    private static Exception Thrown(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("Nothing was thrown.");
    }

    private static void Fail() => throw new UnauthorizedAccessException("Access to the path is denied.");

    [Fact]
    public void TheBoxHasNoStackTraceAndTheLogHasIt()
    {
        var log = new AppLog(_folder);

        var text = UnhandledError.Report(Thrown(Fail), log);

        Assert.Contains("Access to the path is denied.", text);
        Assert.Contains("The log has the details: " + log.SessionFile, text);
        Assert.DoesNotContain("   at ", text);
        Assert.DoesNotContain(nameof(UnhandledErrorTests), text);
        var written = File.ReadAllText(log.SessionFile!);
        Assert.Contains("System.UnauthorizedAccessException: Access to the path is denied.", written);
        Assert.Contains(nameof(UnhandledErrorTests) + "." + nameof(Fail), written);
    }

    [Fact]
    public void AWrapperGivesWayToWhatIsInsideIt()
    {
        var inner = new InvalidOperationException("The installer is not an MSI database.");

        var text = UnhandledError.Text(new TargetInvocationException(inner), @"C:\logs\app.log");

        Assert.Contains(inner.Message, text);
        Assert.DoesNotContain("target of an invocation", text);
    }

    [Fact]
    public void ALogThatCannotBeWrittenIsSaid() =>
        Assert.Contains("The log could not be written.", UnhandledError.Text(new IOException("The disk is full."), null));

    [Fact]
    public void AnErrorOutsideTheDispatcherGoesToTheLogWithItsStackAndOpensNoBox()
    {
        var log = new AppLog(_folder);

        UnhandledError.ReportToLog(Thrown(Fail), "task", log);
        UnhandledError.ReportToLog("not an exception", "thread", log);

        var written = File.ReadAllText(log.SessionFile!);
        Assert.Contains("Unhandled error (task). System.UnauthorizedAccessException: Access to the path is denied.", written);
        Assert.Contains(nameof(UnhandledErrorTests) + "." + nameof(Fail), written);
        Assert.Contains("Unhandled error (thread). An object of type String was thrown.", written);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void AStartThatFailedBeforeTheWindowOpenedEndsTheApp(bool hostBuilt, bool windowOpened, bool ends) =>
        Assert.Equal(ends, UnhandledError.EndsTheApp(hostBuilt, windowOpened));

    [Fact]
    public void NoOtherErrorBoxOfTheAppPutsAStackTraceOnScreen()
    {
        var source = Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");
        var offenders = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains(".StackTrace", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }
}
