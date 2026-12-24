using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-283: a run of named test classes on the lab gets its command from tools/lab-tests/Run-LabClasses.ps1. A command that a person wrote by hand held
/// <c>--logger:console;verbosity=normal</c> with no quotes: PowerShell ends a command at the semicolon, so it ran <c>verbosity=normal</c> as a command of its
/// own after the tests, and the run ended with exit code 1 after tests that passed. These tests read the command of the script with the parser of Windows
/// PowerShell. They start no test and contact no computer.
/// </summary>
public sealed class LabClassRunCommandTests
{
    private static string Script => Path.Combine(CatalogServiceTests.RepositoryRoot(), "tools", "lab-tests", "Run-LabClasses.ps1");

    // Writes one line for each command of the text ("command|<name>|<arguments, joined with a tab>") and one for each error of the parser ("error|<message>").
    private const string ListCommands = """
        param($Script, $Classes, $Text)
        $ErrorActionPreference = 'Stop'
        if (-not $Text) { $Text = (& $Script -Class $Classes -ShowCommand) -join "`r`n" }
        $tokens = $null; $errors = $null
        $tree = [System.Management.Automation.Language.Parser]::ParseInput($Text, [ref]$tokens, [ref]$errors)
        foreach ($e in $errors) { "error|$($e.Message)" }
        foreach ($c in $tree.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
            $rest = @($c.CommandElements | Select-Object -Skip 1 | ForEach-Object { if ($_ -is [System.Management.Automation.Language.StringConstantExpressionAst] -or $_ -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) { $_.Value } else { $_.Extent.Text } })
            "command|$($c.GetCommandName())|$($rest -join "`t")"
        }
        """;

    private static async Task<string[]> Commands(string classes, string text = "")
    {
        var run = await PowerShellChild.RunAsync(ListCommands, "ap-labclasses", [Script, classes, text]);
        Assert.True(run.ExitCode == 0, run.StdOut + run.StdErr);
        return run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    [Fact]
    public async Task TheCommandOfAClassRunIsOneCallOfVstestWithEachLoggerInOneArgument()
    {
        var lines = await Commands("StageLockTests,ApplicationPackagerEngine.Tests.RunCancellationTests");

        Assert.DoesNotContain(lines, line => line.StartsWith("error|", StringComparison.Ordinal));
        var call = Assert.Single(lines, line => line.StartsWith("command|", StringComparison.Ordinal));
        var parts = call.Split('|', 3);
        Assert.EndsWith(@"\dotnet.exe", parts[1]);
        var arguments = parts[2].Split('\t');
        Assert.Equal(5, arguments.Length);
        Assert.Equal("vstest", arguments[0]);
        Assert.EndsWith("ApplicationPackagerEngine.Tests.dll", arguments[1]);
        // A short name stands between two points, so StageLockTests does not take a class whose name only starts or ends with that text.
        Assert.Equal("--TestCaseFilter:FullyQualifiedName~.StageLockTests.|FullyQualifiedName~ApplicationPackagerEngine.Tests.RunCancellationTests.", arguments[2]);
        Assert.Equal(@"--logger:trx;LogFileName=$RunOutput\classes.trx", arguments[3]);
        Assert.Equal("--logger:console;verbosity=normal", arguments[4]);
    }

    [Fact]
    public async Task TheSameReadingFindsTheDefectOfACommandWithNoQuotes()
    {
        // The control: the form that failed on the lab. The reading above must see the second command, or it proves nothing about the script.
        var lines = await Commands("NoClass", @"& C:\tools\dotnet\dotnet.exe vstest .\Tests.dll --logger:console;verbosity=normal");

        Assert.Equal(2, lines.Count(line => line.StartsWith("command|", StringComparison.Ordinal)));
        Assert.Contains("command|verbosity=normal|", lines);
    }

    [Theory]
    [InlineData("Stage'Lock")]
    [InlineData("StageLockTests;calc")]
    [InlineData("Stage LockTests")]
    [InlineData("StageLockTests|Other")]
    [InlineData("$(calc)")]
    [InlineData("")]
    public async Task ANameThatIsNoClassNameStopsTheScriptBeforeAnyCommandIsBuilt(string name)
    {
        var run = await PowerShellChild.RunAsync(
            "param($Script, $Classes)\r\n$ErrorActionPreference = 'Stop'\r\ntry { & $Script -Class $Classes -ShowCommand; 'built' } catch { \"refused: $($_.Exception.Message)\" }",
            "ap-labclasses", [Script, name]);

        Assert.True(run.ExitCode == 0, run.StdOut + run.StdErr);
        Assert.Contains("refused: ", run.StdOut);
        Assert.DoesNotContain("built", run.StdOut);
        Assert.DoesNotContain("dotnet", run.StdOut);
    }

    private static string Trx(int total, int passed, params string[] classes) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <TestDefinitions>
            {string.Concat(classes.Select(c => $"<UnitTest name=\"{c}.A\"><TestMethod className=\"{c}\" name=\"A\" /></UnitTest>"))}
          </TestDefinitions>
          <ResultSummary outcome="Completed"><Counters total="{total}" executed="{total}" passed="{passed}" failed="{total - passed}" /></ResultSummary>
        </TestRun>
        """;

    /// <summary>The answer of the script for a result file: the line of counts, or "refused: " and the reason.</summary>
    private static async Task<string> CheckResult(string trxText, string classes)
    {
        var folder = Directory.CreateTempSubdirectory("apd-labclasses-").FullName;
        try
        {
            var trx = Path.Combine(folder, "classes.trx");
            File.WriteAllText(trx, trxText);
            var run = await PowerShellChild.RunAsync(
                "param($Script, $Classes, $Trx)\r\n$ErrorActionPreference = 'Stop'\r\ntry { & $Script -Class $Classes -CheckResult $Trx } catch { \"refused: $($_.Exception.Message)\" }",
                "ap-labclasses", [Script, classes, trx]);
            Assert.True(run.ExitCode == 0, run.StdOut + run.StdErr);
            return run.StdOut.Trim();
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task AResultWithATestOfEachNamedClassGivesTheCounts()
    {
        var answer = await CheckResult(
            Trx(7, 6, "ApplicationPackagerEngine.Tests.StageLockTests", "ApplicationPackagerEngine.Tests.Signing.ScriptSigningServiceTests"),
            "StageLockTests,ApplicationPackagerEngine.Tests.Signing.ScriptSigningServiceTests");

        Assert.Equal("total 7, passed 6, failed 1, not executed 0", answer);
    }

    [Fact]
    public async Task AClassNameThatMatchesNoTestFailsTheRun()
    {
        // vstest ends a run whose filter matches no test with exit code 0. A name with a typing error must not give a run that passed.
        var answer = await CheckResult(Trx(3, 3, "ApplicationPackagerEngine.Tests.StageLockTests", "ApplicationPackagerEngine.Tests.OtherStageLockTests"), "StageLockTests,StageLokTests");

        Assert.Equal("refused: No test ran for: StageLokTests. Check the names of the classes.", answer);
    }

    [Fact]
    public async Task AShortNameDoesNotCountATestOfAClassWhoseNameOnlyEndsWithIt()
    {
        var answer = await CheckResult(Trx(3, 3, "ApplicationPackagerEngine.Tests.OtherStageLockTests"), "StageLockTests");

        Assert.StartsWith("refused: No test ran for: StageLockTests.", answer);
    }

    [Fact]
    public async Task AResultWithNoTestFailsTheRun()
    {
        var answer = await CheckResult(Trx(0, 0), "StageLockTests");

        Assert.StartsWith("refused: The result file holds no test:", answer);
    }

    [Fact]
    public void TheScriptReadsTheLockOfAnotherRunAndNeverRemovesIt()
    {
        var text = File.ReadAllText(Script);

        foreach (var forbidden in new[] { "Remove-Item", "Stop-Process", "taskkill", ".Kill(", "logoff", "tsdiscon", "Restart-Computer", "Stop-Computer", "Set-Content", "Out-File" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        // The guard of the lab scripts stands before the first remote command.
        var guard = text.IndexOf("Assert-LabTarget $Target", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < text.IndexOf("Invoke-Command", StringComparison.Ordinal), "The lab guard does not stand before the first remote command.");
    }
}
