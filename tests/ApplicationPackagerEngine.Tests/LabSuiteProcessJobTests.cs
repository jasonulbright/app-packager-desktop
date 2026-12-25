using System.Diagnostics;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The lab suite script stops its test processes through a job object (tools/lab-tests/ProcessJob.ps1). A first form of the script walked parent
/// process ids and ended the signed-in session of a lab client. These tests run the real helper in Windows PowerShell with processes of their own.
/// </summary>
public sealed class LabSuiteProcessJobTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("apd-job-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string LabFile(string name) => Path.Combine(CatalogServiceTests.RepositoryRoot(), "tools", "lab-tests", name);

    private const string Scenario = """
        param($Helper, $Dir)
        $ErrorActionPreference = 'Stop'
        . $Helper
        $sleep = @('-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 120')
        # A process that the run did not start: it must survive.
        $bystander = Start-Process powershell.exe -ArgumentList $sleep -PassThru -WindowStyle Hidden
        $pidFile = Join-Path $Dir 'child.txt'
        $parent = Join-Path $Dir 'parent.ps1'
        # The child starts after the parent had time to join the job.
        $lines = @(
            'param($PidFile)'
            'Start-Sleep -Seconds 3'
            '$c = Start-Process powershell.exe -ArgumentList ''-NoProfile'',''-NonInteractive'',''-Command'',''Start-Sleep -Seconds 120'' -PassThru -WindowStyle Hidden'
            'Set-Content -LiteralPath $PidFile -Value $c.Id'
            'Start-Sleep -Seconds 120')
        Set-Content -LiteralPath $parent -Encoding Ascii -Value $lines
        try {
            $run = Start-JobProcess -FilePath powershell.exe -ArgumentList @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', "`"$parent`"", "`"$pidFile`"")
            $deadline = (Get-Date).AddSeconds(60)
            while ((Get-Date) -lt $deadline -and -not ((Test-Path -LiteralPath $pidFile) -and (Get-Content -LiteralPath $pidFile -ErrorAction SilentlyContinue))) { Start-Sleep -Milliseconds 300 }
            # The object of the child is taken while the child runs, so it keeps naming that very process.
            $child = Get-Process -Id ([int](Get-Content -LiteralPath $pidFile))
            $null = $child.Handle
            Stop-JobProcess $run
            "parentExited=$($run.Process.WaitForExit(15000))"
            "childExited=$($child.WaitForExit(15000))"
            Start-Sleep -Seconds 2
            "bystanderAlive=$(-not $bystander.HasExited)"
            Stop-JobProcess $run
            'secondStop=ok'
        }
        finally { if (-not $bystander.HasExited) { $bystander.Kill() } }
        """;

    [Fact]
    public async Task StoppingARunEndsItsProcessesAndTheirChildrenAndNothingElse()
    {
        var scenario = Path.Combine(_dir, "scenario.ps1");
        File.WriteAllText(scenario, Scenario);
        // The scenario leaves the process id of its child in its folder. Each start gets a new folder, so a second start after a crash of
        // Windows PowerShell reads no file of the first one. The limit stops a scenario that hangs, with the processes it started.
        var starts = 0;
        var run = await PowerShellChild.RunAsync(() =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(_dir, "start-" + ++starts)).FullName;
            var start = new ProcessStartInfo("powershell.exe");
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scenario, LabFile("ProcessJob.ps1"), folder })
                start.ArgumentList.Add(a);
            WindowsPowerShellHost.ApplyLogonModulePath(start);
            return BoundedChild.RunAsync(start, TimeSpan.FromMinutes(3));
        });
        var output = run.StdOut;

        Assert.True(run.ExitCode == 0, run.StdErr + output);
        foreach (var expected in new[] { "parentExited=True", "childExited=True", "bystanderAlive=True", "secondStop=ok" })
            Assert.Contains(expected, output);
    }

    private const string OwnerScenario = """
        param($Helper, $Dir)
        $ErrorActionPreference = 'Stop'
        . $Helper
        $run = Start-JobProcess -FilePath powershell.exe -ArgumentList @('-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 120')
        Set-Content -LiteralPath (Join-Path $Dir 'member.txt') -Value $run.Process.Id
        Start-Sleep -Seconds 120
        """;

    [Fact]
    public async Task WhenTheOwnerOfARunEndsWindowsEndsTheMembers()
    {
        var scenario = Path.Combine(_dir, "owner.ps1");
        File.WriteAllText(scenario, OwnerScenario);
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scenario, LabFile("ProcessJob.ps1"), _dir })
            start.ArgumentList.Add(a);
        WindowsPowerShellHost.ApplyLogonModulePath(start);
        var file = Path.Combine(_dir, "member.txt");
        var id = 0;
        // An owner that crashed before it wrote the id of its member is started once more; Windows ended the member of the first owner with it.
        using var owner = await PowerShellChild.StartUntilReadyAsync(start, () =>
        {
            if (id == 0 && File.Exists(file))
                try { _ = int.TryParse(File.ReadAllText(file).Trim(), out id); } catch (IOException) { }
            return id != 0;
        }, TimeSpan.FromSeconds(90));
        Process? member = null;
        try
        {
            Assert.NotEqual(0, id);
            member = Process.GetProcessById(id);
            _ = member.Handle;

            // The owner is ended with the handle of its own start; its finally blocks do not run.
            owner.Kill();

            Assert.True(member.WaitForExit(15_000), "the member of the job outlived the owner of the job");
        }
        finally
        {
            if (!owner.HasExited) owner.Kill();
            member?.Dispose();
        }
    }

    [Theory]
    [InlineData("Run-LabSuite.ps1")]
    [InlineData("ProcessJob.ps1")]
    [InlineData("Run-InSession.ps1")]
    public void TheLabScriptsHaveNoOtherWayToStopAProcess(string name)
    {
        var script = File.ReadAllText(LabFile(name));
        foreach (var forbidden in new[] { "Stop-Process", "taskkill", "ParentProcessId", ".Kill(", "OpenProcess", "Win32_Process", "tsdiscon", "Restart-Computer", "logoff.exe" })
            Assert.DoesNotContain(forbidden, script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"(?m)^\s*(kill|spps)\s", script);
        Assert.Contains("JobProcess", script);
    }
}
