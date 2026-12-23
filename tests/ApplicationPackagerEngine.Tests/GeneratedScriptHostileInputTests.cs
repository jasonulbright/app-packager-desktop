using System.Text;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Signing;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Generated PowerShell is parsed by Windows PowerShell 5.1 with hostile input: typographic quotes, a lone carriage return and a sequence
/// that expands in a double-quoted string. The parse has no error, and no text of the input becomes a command.
/// </summary>
public sealed class GeneratedScriptHostileInputTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-hostile-" + Guid.NewGuid().ToString("N")[..8]);

    public GeneratedScriptHostileInputTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    /// <summary>The parse error count and the number of Write-Output INJECTED commands of a script file, as Windows PowerShell 5.1 reads it.</summary>
    private (int Errors, int Injected) Parse(string script)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, script, new UTF8Encoding(true));
        var output = SigningCertificateFixture.RunWindowsPowerShell(
            "$t = $null; $e = $null; " +
            $"$ast = [System.Management.Automation.Language.Parser]::ParseFile({SigningCertificateFixture.PsLiteral(path)}, [ref]$t, [ref]$e); " +
            "$hits = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Write-Output' -and $n.Extent.Text -match '^Write-Output\\s+INJECTED' }, $true)); " +
            "Write-Output (\"{0} {1}\" -f @($e).Count, $hits.Count)").Last().Split(' ');
        return (int.Parse(output[0]), int.Parse(output[1]));
    }

    private static string Evaluate(string expression, string extractRoot)
    {
        var line = SigningCertificateFixture.RunWindowsPowerShell(
            $"$extractRoot = {SigningCertificateFixture.PsLiteral(extractRoot)}; $v = {expression}; [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$v))").Last();
        return Encoding.UTF8.GetString(Convert.FromBase64String(line));
    }

    [Theory]
    [InlineData("/D=\"{extractdir}\"", "/D=\"C:\\Media\"")]
    [InlineData("/X:{extractdir}", "/X:C:\\Media")]
    [InlineData("{extractdir}", "C:\\Media")]
    [InlineData("{ExtractDir}\\a\\{EXTRACTDIR}", "C:\\Media\\a\\C:\\Media")]
    [InlineData("$(Write-Output INJECTED){extractdir}", "$(Write-Output INJECTED)C:\\Media")]
    [InlineData("\u2019;Write-Output INJECTED;\u2018{extractdir}", "\u2019;Write-Output INJECTED;\u2018C:\\Media")]
    [InlineData("\"{extractdir}\";Write-Output INJECTED;\"", "\"C:\\Media\";Write-Output INJECTED;\"")]
    public void TheExtractDirArgument_IsOneStringThatIsNeverExpandedOrClosedEarly(string token, string expected)
    {
        var expression = WrapperGeneratorService.ExtractDirExpression(token)!;

        Assert.Equal((0, 0), Parse("$extractRoot = 'C:\\Media'\r\n$args1 = @(" + expression + ")\r\n"));
        Assert.Equal(Base64(expected), Base64(Evaluate(expression, "C:\\Media")));
    }

    [Fact]
    public void ATokenWithoutThePlaceholder_HasNoExpression() =>
        Assert.Null(WrapperGeneratorService.ExtractDirExpression("/Q"));

    [Theory]
    [InlineData("/D=\"{extractdir}\"")]
    [InlineData("/X:{extractdir} \"a b\" $(Write-Output INJECTED)")]
    [InlineData("/X:{extractdir} \u2019;Write-Output INJECTED;\u2018")]
    public void TheExtractSetupWrappers_ParseWithNoErrorAndNoInjectedCommand(string extractArgs)
    {
        var config = new ExtractSetupConfig { ExtractArgs = extractArgs, ExtractDirName = "Media_1", InnerSetupPath = "setup.exe" };
        new WrapperGeneratorService().GenerateExtractSetupWrappers(_root, "payload.exe", config, "/Q", "/Q /U");

        Assert.Equal((0, 0), Parse(File.ReadAllText(Path.Combine(_root, "install.ps1"))));
        Assert.Equal((0, 0), Parse(File.ReadAllText(Path.Combine(_root, "uninstall.ps1"))));
    }

    private static StageManifest ScriptDetection(string text) => new()
    {
        AppName = "App", Publisher = "Vendor", SoftwareVersion = "1.0",
        Detection = new StageDetection { Type = "Script", ScriptLanguage = "PowerShell", ScriptText = text }
    };

    [Theory]
    [InlineData("'")]
    [InlineData("\u2018")]
    [InlineData("\u2019")]
    [InlineData("\u201A")]
    [InlineData("\u201B")]
    public void ALoneCarriageReturnBeforeTheHereStringTerminator_IsRefused(string quote)
    {
        var manifest = ScriptDetection($"exit 0\r{quote}@\rWrite-Output INJECTED\r");

        var ex = Assert.Throws<InvalidOperationException>(() =>
            MecmTarget.BuildPackageScript(manifest, "App", @"\\server\share\App", "P01", "c", 15, 30));
        Assert.Contains("here-string terminator", ex.Message);
    }

    [Fact]
    public void ADetectionScriptWithLoneCarriageReturns_IsEmbeddedWithCrLfLineEndsOnly()
    {
        var script = MecmTarget.BuildPackageScript(
            ScriptDetection("$a = 1\r$b = \"x\"\rWrite-Output INJECTED\r"), "App", @"\\server\share\App", "P01", "c", 15, 30);

        var start = script.IndexOf("@'\r\n", StringComparison.Ordinal);
        var end = script.IndexOf("\r\n'@", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var body = script[start..end];
        Assert.DoesNotMatch(@"\r(?!\n)", body);
        Assert.DoesNotMatch(@"(?<!\r)\n", body);
        Assert.Equal((0, 0), Parse(script));
    }

    [Theory]
    [InlineData("\u2018")]
    [InlineData("\u2019")]
    [InlineData("\u201A")]
    [InlineData("\u201B")]
    public void TheIntuneRequirementScript_KeepsEveryQuoteCharacterInsideItsLiteral(string quote)
    {
        var hostile = $"x{quote}; Write-Output INJECTED; {quote}y";
        var doc = new ConditionTemplateDocument
        {
            Conditions = [new ConditionTemplate
            {
                Id = "q", GlobalConditionName = "Q", Kind = "Wql", RuleType = "CommonValue",
                Namespace = $"root\\cimv2{quote}; Write-Output INJECTED; {quote}", Class = "Win32_Processor", Property = "Name"
            }]
        };

        var translation = IntuneRequirementRules.Translate([new StageRequirement { ConditionId = "q", Value = hostile }], doc).Single();

        Assert.True(translation.Translated, translation.Gap);
        var script = Encoding.UTF8.GetString(Convert.FromBase64String((string)translation.Rule!["scriptContent"]!));
        Assert.Equal((0, 0), Parse(script));
        Assert.Contains($"$values -contains 'x{quote}{quote}; Write-Output INJECTED; {quote}{quote}y'", script);
    }

    [Fact]
    public void TheTargetSecretBlock_CreatesTheFolderWithoutForceAndParses()
    {
        var block = TargetSecretScript.BuildBlock(new TargetSecretConfig { FolderName = "Acme-Sql", FileName = "sa.dpapi", Label = "Acme Sql" });

        var create = block.Split("\r\n").Single(l => l.Contains("New-Item -ItemType Directory", StringComparison.Ordinal));
        Assert.DoesNotContain("-Force", create);
        Assert.Equal((0, 0), Parse(block));
    }

    [Fact]
    public void TheTargetSecretScript_RefusesAHostileLabelAndKeepsAHostileInstallLineParsable()
    {
        Assert.Throws<InvalidOperationException>(() => TargetSecretScript.BuildBlock(
            new TargetSecretConfig { FolderName = "F", FileName = "f.dpapi", Label = "x\u2019; Write-Output INJECTED; \u2018" }));

        var config = new TargetSecretConfig { FolderName = "F", FileName = "f.dpapi" };
        var line = "$proc = Start-Process -FilePath 'a.exe' -ArgumentList @('/p {TargetSecret} \u2019\u2019; Write-Output INJECTED; \u2018\u2018 $(x)')";
        Assert.Equal((0, 0), Parse(TargetSecretScript.Apply(line, config)));
    }

    [Theory]
    [InlineData("Write-Output 'a'\r\nWrite-Output 'b'")]
    [InlineData("param($A)\r\nWrite-Output $A")]
    [InlineData("param([string]$A, [int]$B = 2)\r\nWrite-Output $A")]
    [InlineData("# a comment with param ($x)\r\nWrite-Output 'a'")]
    [InlineData("<# block\r\nparam ($x) #>\r\nWrite-Output 'a'")]
    public void TheUtf8Prefix_IsPlacedWhereTheScriptStillParses(string script)
    {
        var text = WindowsPowerShellHost.WithUtf8Output(script, out var applied);

        Assert.True(applied);
        Assert.Contains(WindowsPowerShellHost.Utf8OutputPrefix, text);
        Assert.Equal((0, 0), Parse(text));
    }

    [Theory]
    [InlineData("[CmdletBinding()]\r\nparam($A)\r\nWrite-Output $A")]
    [InlineData("param([ValidateSet('a')]$A)\r\nWrite-Output $A")]
    [InlineData("param($A = (Get-Date))\r\nWrite-Output $A")]
    [InlineData("param(\r\n  # 1) the name\r\n  $A)\r\nWrite-Output $A")]
    [InlineData("using namespace System.Text\r\nWrite-Output 'a'")]
    [InlineData("param($A = \u2018a)b\u2019)\r\nWrite-Output $A")]
    [InlineData("param($A = \u201Ca)b\u201D)\r\nWrite-Output $A")]
    [InlineData("begin { Write-Output 'ok' }")]
    [InlineData("# first\r\nprocess { Write-Output $_ }")]
    [InlineData("param($A)\r\nbegin { Write-Output 'ok' }")]
    [InlineData("param($A)\r\ndynamicparam { }\r\nend { }")]
    public void AScriptThatStartsWithABlockIsLeftAsItIs(string script)
    {
        var text = WindowsPowerShellHost.WithUtf8Output(script, out var applied);

        Assert.False(applied);
        Assert.Equal(script, text);
    }
}
