using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Q-223 review 2 (N6, N8): the changelog lines and the structure of the page that describes the strip.</summary>
public sealed class ConfigMgrReconnectDocsTests
{
    private static string Repo(params string[] parts) => Path.Combine([CatalogServiceTests.RepositoryRoot(), .. parts]);

    private static readonly string[] Verbs = ["Add", "Fix", "Test", "Show", "Change", "Remove", "Use", "Keep", "Stop", "Start", "Allow", "Mask", "Retest", "Name", "Say"];

    [Fact]
    public void EveryLineOfTheUnreleasedSectionIsOneShortSentenceThatStartsWithAVerb()
    {
        var text = File.ReadAllText(Repo("CHANGELOG.md")).Replace("\r\n", "\n");
        var start = text.IndexOf("## [Unreleased]", StringComparison.Ordinal);
        var end = text.IndexOf("\n## [", start + 1, StringComparison.Ordinal);
        var section = text[start..(end < 0 ? text.Length : end)];
        var bullets = section.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..].Trim()).ToList();

        Assert.NotEmpty(bullets);
        Assert.All(bullets, line =>
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(words.Length <= 15, $"{words.Length} words: {line}");
            Assert.Contains(words[0], Verbs);
            Assert.EndsWith(".", line);
            Assert.DoesNotMatch(@"(?i)\b(because|so that|review|finding)\b", line);
        });
    }

    [Fact]
    public void TheConnectionsButtonIsDescribedInTheStripSectionAndNotUnderTheTestHeading()
    {
        var text = File.ReadAllText(Repo("docs", "core", "packages.md")).Replace("\r\n", "\n");
        var strip = text.IndexOf("## The context strip", StringComparison.Ordinal);
        var test = text.IndexOf("### Test the ConfigMgr connection again", StringComparison.Ordinal);
        var next = text.IndexOf("\n## ", test, StringComparison.Ordinal);
        var connections = Regex.Match(text, @"The button \*\*Connections\*\*").Index;

        Assert.True(strip >= 0 && test > strip && next > test);
        Assert.InRange(connections, strip, test - 1);
        var testSection = text[test..next];
        Assert.DoesNotContain("The button **Connections**", testSection);
    }

    [Fact]
    public void TheDocsNameTheRetriesOfTheFailuresThatAWaitCanCure()
    {
        var text = File.ReadAllText(Repo("docs", "core", "packages.md")).Replace("\r\n", "\n");
        Assert.Contains("every 10 minutes", text);
        Assert.Contains("site drive", text);
        Assert.Contains("90 seconds", text);
    }

    // Review 3, D9: the lexicon name of the console, and the wait of a network change.

    [Fact]
    public void TheTestSectionUsesTheNameOfTheConfigurationManagerConsoleAndTheWaitOfTheNetwork()
    {
        var text = File.ReadAllText(Repo("docs", "core", "packages.md")).Replace("\r\n", "\n");
        var test = text.IndexOf("### Test the ConfigMgr connection again", StringComparison.Ordinal);
        var next = text.IndexOf("\n## ", test, StringComparison.Ordinal);
        var section = text[test..next];

        Assert.Contains("the Configuration Manager console is not installed", section);
        Assert.DoesNotMatch(@"(?<!Manager )(?<!ConfigMgr )\bthe console\b", section);
        Assert.Contains("network change waits only 30 seconds", section);
    }

    // Review 5, N12: the docs name the fixed reasons, what the log keeps, the host in a narrow window and the planned retest.

    [Fact]
    public void TheDocsDescribeTheFixedReasonsTheLogTheNarrowWindowAndThePlannedRetest()
    {
        var text = File.ReadAllText(Repo("docs", "core", "packages.md")).Replace("\r\n", "\n");
        Assert.Contains("The reason is not known. The log has the detail.", text);
        Assert.Contains("It is never the text of the error.", text);
        Assert.Contains("replaces the user information of a URL with `***@`", text);
        Assert.Contains("cuts the text at 8 KB", text);
        Assert.Contains("hides the host name when less than 80 px are left", text);
        Assert.Contains("the next test comes within 30 seconds", text);
    }
}
