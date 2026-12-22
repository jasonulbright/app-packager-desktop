using System.Runtime.CompilerServices;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The lines of the session log are written by one background task (B3-4). The thread that logs queues a line and goes on. After a flush every line
/// is in both files, in the order of its thread, and none is lost.
/// </summary>
public sealed class SessionLogWriterTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "apd-session-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestCleanup.DeleteDirectory(_folder);

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void EveryLineOfSeveralThreadsReachesBothFilesInTheOrderOfItsThread()
    {
        var token = Guid.NewGuid().ToString("N");
        var page = (PackagesViewModel)RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
        const int threads = 4;
        const int lines = 300;

        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads },
            thread => { for (var i = 0; i < lines; i++) page.AppendLog($"{token} t{thread} n{i:D4}"); });
        Assert.True(PackagesViewModel.FlushLog(TimeSpan.FromSeconds(60)), "The log did not reach the disk in time.");

        foreach (var file in new[] { PackagesViewModel.SessionLogFile, Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(PackagesViewModel.SessionLogFile))!, "packr.log") })
        {
            var text = ReadShared(file).Split(Environment.NewLine);
            for (var thread = 0; thread < threads; thread++)
            {
                var mine = text.Where(l => l.Contains($"{token} t{thread} ", StringComparison.Ordinal)).ToList();
                Assert.Equal(Enumerable.Range(0, lines).Select(i => $"{token} t{thread} n{i:D4}"), mine.Select(l => l[(l.IndexOf(token, StringComparison.Ordinal))..]));
            }
        }
    }

    [Fact]
    public void ALogLineReturnsBeforeTheFileIsWrittenAndAFlushWaitsForIt()
    {
        var writer = new SessionLogWriter();
        var session = Path.Combine(_folder, "Logs", "packr-test.log");
        var rolling = Path.Combine(_folder, "packr.log");
        writer.StartSession(Path.Combine(_folder, "Logs"), session, rolling, "--- header ---" + Environment.NewLine);
        for (var i = 0; i < 1000; i++) writer.Write(session, rolling, $"line {i}" + Environment.NewLine);

        Assert.True(writer.Flush(TimeSpan.FromSeconds(30)));

        var text = ReadShared(session).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("--- header ---", text[0]);
        Assert.Equal(Enumerable.Range(0, 1000).Select(i => $"line {i}"), text.Skip(1));
        Assert.Equal(1000, ReadShared(rolling).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Count(l => l.StartsWith("line ", StringComparison.Ordinal)));
    }

    [Fact]
    public void ANewSessionStartsAFreshSessionFileAndKeepsTheRollingFile()
    {
        var writer = new SessionLogWriter();
        var logs = Path.Combine(_folder, "Logs");
        var rolling = Path.Combine(_folder, "packr.log");
        var first = Path.Combine(logs, "packr-1.log");
        var second = Path.Combine(logs, "packr-2.log");
        writer.StartSession(logs, first, rolling, "--- one ---" + Environment.NewLine);
        writer.Write(first, rolling, "from one" + Environment.NewLine);
        writer.StartSession(logs, second, rolling, "--- two ---" + Environment.NewLine);
        writer.Write(second, rolling, "from two" + Environment.NewLine);

        Assert.True(writer.Flush(TimeSpan.FromSeconds(30)));

        Assert.DoesNotContain("from two", ReadShared(first));
        Assert.Contains("from two", ReadShared(second));
        var rollingText = ReadShared(rolling);
        Assert.True(rollingText.IndexOf("from one", StringComparison.Ordinal) < rollingText.IndexOf("--- two ---", StringComparison.Ordinal));
        Assert.Contains("from two", rollingText);
    }

    [Fact]
    public void AFileThatAReaderHoldsDoesNotStopTheWriterAndIsNotLocked()
    {
        var writer = new SessionLogWriter();
        var logs = Path.Combine(_folder, "Logs");
        var session = Path.Combine(logs, "packr-3.log");
        var rolling = Path.Combine(_folder, "packr.log");
        writer.StartSession(logs, session, rolling, "--- header ---" + Environment.NewLine);
        writer.Write(session, rolling, "first" + Environment.NewLine);
        Assert.True(writer.Flush(TimeSpan.FromSeconds(30)));

        // A reader opens the file while the writer holds it, then more lines arrive.
        using var reader = new FileStream(session, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        writer.Write(session, rolling, "second" + Environment.NewLine);
        Assert.True(writer.Flush(TimeSpan.FromSeconds(30)));

        Assert.Contains("second", ReadShared(session));
    }
}
