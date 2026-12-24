using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Q-223 review 2 (N6, N8): the changelog lines and the structure of the page that describes the strip.</summary>
public sealed class ConfigMgrReconnectDocsTests
{
    private static string Repo(params string[] parts) => Path.Combine([CatalogServiceTests.RepositoryRoot(), .. parts]);

    private static readonly string[] Verbs = ["Add", "Fix", "Test", "Show", "Change", "Remove", "Use", "Keep", "Stop", "Start", "Allow", "Mask", "Retest", "Name", "Say", "Offer", "Read", "Rank", "Hide", "Accept"];

    /// <summary>The pane of the main window (216 px) and the two margins of its header (24 px each): the strip of the main window is this much narrower than the window (Shell.xaml).</summary>
    private const double PaneAndMargins = 216 + 24 + 24;

    /// <summary>The margin between the site text and the host of the strip (ContextStrip.xaml).</summary>
    private const double HostMargin = 8;

    [Fact]
    public void EveryLineOfTheUnreleasedSectionIsOneShortSentenceThatStartsWithAVerb()
    {
        var text = File.ReadAllText(Repo("CHANGELOG.md")).Replace("\r\n", "\n");
        // After a release the section is named for the version: read the newest section then.
        var start = text.IndexOf("## [2026.1207.73]", StringComparison.Ordinal);
        Assert.True(start >= 0, "The changelog has no section 2026.1207.73.");
        var end = text.IndexOf("\n## [", start + 1, StringComparison.Ordinal);
        var section = text[start..(end < 0 ? text.Length : end)];
        var bullets = section.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..].Trim()).ToList();

        Assert.NotEmpty(bullets);
        // Review 7, F12: the lines that a user sees (the button, the new test by itself, the reason, the narrow window and the other fixes of the release), not a line for each step of the work.
        Assert.True(bullets.Count <= 12, $"{bullets.Count} lines in Unreleased.");
        Assert.Contains(bullets, l => l.Contains("button Test", StringComparison.Ordinal));
        Assert.Contains(bullets, l => l.Contains("again by itself", StringComparison.Ordinal));
        Assert.Contains(bullets, l => l.Contains("reason", StringComparison.Ordinal));
        Assert.Contains(bullets, l => l.Contains("narrow", StringComparison.Ordinal));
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
        Assert.Contains("`The reason is not known.`", text);
        Assert.DoesNotContain("The log has the detail", text);
        Assert.Contains("It is never the text of the error.", text);
        // Review 6, M10: the reason is one or two short sentences, and the example is the whole sentence of the strip.
        Assert.Contains("one or two short sentences from a fixed list", text);
        Assert.Contains("`The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong.`", text);
        // The log holds the code, the type and the sentence, and no text of an error.
        Assert.Contains("The log never holds the text of an error message or of an inner exception", text);
        Assert.Contains("stable code of the failure", text);
        Assert.Contains($"hides the host name when less than {ApplicationPackagerUI.Controls.ContextStrip.MinimumHostWidth} px are left", text);
        // Review 8, F4 and F5: the docs state no display scale and no length of a name. The width below which the host hides is arithmetic of the constants of the
        // strip, and the window tests measure it: the rest width, the margin of the host, the least width of the host, and the pane with the margins of the header.
        var rest = ApplicationPackagerUI.Controls.ContextStrip.MainRestWidth;
        var least = ApplicationPackagerUI.Controls.ContextStrip.MinimumHostWidth;
        Assert.Contains($"so it is {PaneAndMargins} px narrower than the window", text);
        Assert.Contains($"narrower than about {rest + HostMargin + least + PaneAndMargins} px ({rest} + {HostMargin} + {least} + {PaneAndMargins})", text);
        Assert.Contains("The host shows whole when the window has room for its text.", text);
        Assert.DoesNotContain("about 20 characters", text);
        Assert.DoesNotContain("about 1400 px", text);
        Assert.DoesNotContain("display scale", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("one line from the tests that nobody asked for", text);
        // Review 8, F2, F3 and F9: a failure has its own count, a failure that comes back after an answer writes again, and the clock of Windows does not move the timer.
        Assert.Contains("Each failure has its own count of the 30 minutes", text);
        Assert.Contains("when the site answered in between and the failure comes back", text);
        Assert.Contains("a change of the clock of Windows does not move", text);
        Assert.Contains("the next test comes within 30 seconds", text);
        // Review 6, M9: the wrap starts below about 1116 px, and the host shows trimmed in the default window.
        Assert.Contains($"narrower than about {rest + PaneAndMargins} px", text);
        var defaultWidth = new ApplicationPackagerUI.Models.AppSettings().WindowWidth;
        Assert.Contains($"In the default window of {defaultWidth} px the host shows with {defaultWidth - PaneAndMargins - rest - HostMargin} px", text);
        Assert.DoesNotContain("narrower than about 1200 px", text);
        // Review 6, M10: the wait of 30 seconds after the end applies to every test that nobody asked for, the timer included.
        Assert.Contains("Every test that nobody asked for, whether the timer, a window switch or a network change starts it, begins at least 30 seconds after the end of the last test.", text);
        // The vocabulary has no imperative (review 6, M12).
        var test = text.IndexOf("### Test the ConfigMgr connection again", StringComparison.Ordinal);
        Assert.DoesNotContain("Check the site code", text[test..text.IndexOf("\n## ", test, StringComparison.Ordinal)]);
    }

    // Review 11, F1: the docs say what each kind of line of the publish log holds.
    [Fact]
    public void ThePublishLogIsDescribedAsTheRunOutputOfThePackagerProcess()
    {
        var text = File.ReadAllText(Repo("docs", "core", "packages.md")).Replace("\r\n", "\n");
        var limits = text.IndexOf("## Limits", StringComparison.Ordinal);
        var next = text.IndexOf("\n## ", limits + 1, StringComparison.Ordinal);

        Assert.True(limits >= 0 && next > limits);
        var sentence = text[limits..next];
        Assert.Contains("The log of a Publish run holds four kinds of line.", sentence);
        Assert.Contains("First, the output of the packager process, as the process wrote it.", sentence);
        Assert.Contains("Second, the standard error of a stage or a package step, as the step reported it: it can hold the text of an error of a file, a download or the staging folder.", sentence);
        Assert.Contains("Third, sentences that the app wrote", sentence);
        Assert.Contains("the type of the exception and the sentence \"The step failed.\", never the text of the exception.", sentence);
        Assert.Contains("A failed connection to the site writes its stable code, the type and one sentence.", sentence);
    }
}
