using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The copy of the .intunewin file to the ConfigMgr share does not run on the thread of the window (B3-2). The copy of a large file to a
/// network path stops the window for as long as it takes; the report line after it still returns to the thread of the caller.
/// </summary>
public sealed class IntuneShareCopyThreadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-intune-copy-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestCleanup.DeleteDirectory(_root);

    [Fact]
    public async Task TheShareCopyLeavesTheCallerFreeAndReportsOnItsThread()
    {
        Directory.CreateDirectory(Path.Combine(_root, "source"));
        var source = Path.Combine(_root, "source", "package.intunewin");
        await File.WriteAllBytesAsync(source, new byte[16 * 1024 * 1024]);
        var content = Path.Combine(_root, "share", "Contoso", "Tool", "1.0");
        var manifest = new StageManifest { AppName = "Tool", DisplayName = "Tool", Publisher = "Contoso", SoftwareVersion = "1.0" };
        var outcome = IntuneRunOutcome.Published("", "") with { ArtifactPath = source };
        var mecm = new PackagingResult { Success = true, NetworkContentPath = content };
        var method = typeof(PackagerExecutionService).GetMethod("CopyIntuneArtifactToShare", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var pump = new PumpContext();

        var run = await pump.RunAsync(async () =>
        {
            var reportThreads = new List<int>();
            var lines = new List<string>();
            var task = (Task<string?>)method.Invoke(null,
                [outcome, mecm, new AppSettings(), manifest, manifest, PublishRunTargets.ConfigMgrAndIntune,
                    (Action<string>)(line => { lines.Add(line); reportThreads.Add(Environment.CurrentManagedThreadId); })])!;
            var stillRunning = !task.IsCompleted;
            var failure = await task;
            return (StillRunning: stillRunning, Failure: failure, Lines: lines, ReportThreads: reportThreads);
        });

        Assert.True(run.StillRunning, "The copy ran to its end on the thread of the caller.");
        Assert.Null(run.Failure);
        Assert.Contains(run.Lines, l => l.StartsWith("Intune package copied to ConfigMgr share:", StringComparison.Ordinal));
        Assert.All(run.ReportThreads, id => Assert.Equal(pump.ThreadId, id));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "share", "Contoso", "Tool"), "*.intunewin"));
    }
}
