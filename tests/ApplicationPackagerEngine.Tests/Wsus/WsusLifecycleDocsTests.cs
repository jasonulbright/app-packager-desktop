using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerBuild;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests.Wsus;

/// <summary>The guide pages of the WSUS update life describe every button, column and command line verb of the window and the command, and the index points to the right page.</summary>
[Trait("Tier", "Full")]
public sealed class WsusLifecycleDocsTests
{
    private static string Repo(params string[] parts) => Path.Combine([CatalogServiceTests.RepositoryRoot(), .. parts]);

    private static string Page(string name) => File.ReadAllText(Repo("docs", "core", name)).Replace("\r\n", "\n");

    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static XDocument Window() => XDocument.Load(Repo("src", "ApplicationPackagerUI", "Views", "Windows", "WsusUpdatesWindow.xaml"));

    [Fact]
    public void ThePageNamesEveryButtonOfTheWindowInBold()
    {
        var page = Page("wsus-updates.md");
        var buttons = Window().Descendants().Where(e => e.Name.LocalName == "Button").Select(e => (string?)e.Attribute("Content")).OfType<string>().ToList();

        Assert.Contains("Clean Up Server", buttons);
        Assert.Contains("Expire Superseded", buttons);
        Assert.Contains("Approve for Removal", buttons);
        Assert.Contains("Export CSV", buttons);
        // Close only closes the window.
        foreach (var button in buttons.Where(b => b != "Close")) Assert.Contains($"**{button}**", page);
    }

    [Fact]
    public void ThePageNamesEveryColumnOfTheListInBold()
    {
        var page = Page("wsus-updates.md");
        var headers = Window().Descendants(Presentation + "DataGridTextColumn").Select(c => (string)c.Attribute("Header")!).ToList();

        Assert.Contains("Revision", headers);
        foreach (var header in headers) Assert.Contains($"**{header}**", page);
    }

    [Fact]
    public void ThePageNamesTheDeadlineBoxAndTheConfirmationDialogs()
    {
        var page = Page("wsus-updates.md");

        Assert.Contains("**Deadline (UTC)**", page);
        foreach (var dialog in new[] { "Expire Superseded Updates", "Clean Up Server", "Expire Updates", "Remove Updates" }) Assert.Contains($"**{dialog}**", page);
    }

    [Fact]
    public void ThePublishingPageDescribesTheStandalonePathTheDeleteLimitAndTheOrphanCleanup()
    {
        var page = Page("wsus-publishing.md");

        Assert.Contains("## A standalone WSUS server", page);
        Assert.Contains("The WSUS console does not list locally published updates.", page);
        Assert.Contains("WSUS does not delete a superseded update while the update that replaced it is on the server.", page);
        Assert.Contains("Clean Up Server", page);
        Assert.Contains("### Repeat a publish", page);
        Assert.Contains("revision", page);
        Assert.Contains("command-line-build.md#wsus-update-commands", page);
    }

    [Fact]
    public void TheUpdatesPageExplainsTheOrphanFolderRulesAndTheDeleteLimit()
    {
        var page = Page("wsus-updates.md");

        Assert.Contains("<Title>_<PackageId>", page);
        Assert.Contains("changed in the last 10 minutes", page);
        Assert.Contains("you cannot remove it while the newer update is on the server", page);
        Assert.Contains($"{Services.Wsus.WsusAdminClient.DefaultCleanupMinimumAgeMinutes} minutes", page);
    }

    [Fact]
    public void TheCommandLinePageListsEveryWsusVerbAndOption()
    {
        var page = Page("command-line-build.md");

        Assert.Contains("## WSUS update commands", page);
        foreach (var verb in WsusVerbs.All) Assert.Contains($"| `{verb}` |", page);
        foreach (var option in new[] { "--package-id", "--deadline", "--csv", "--all-publishers", "--yes" }) Assert.Contains($"`{option}", page);
        Assert.Contains("AppPackagerBuild --wsus <verb>", page);
    }

    [Fact]
    public void TheIndexSaysWhereTheCertificateTrustIs()
    {
        var index = File.ReadAllText(Repo("docs", "index.md")).Replace("\r\n", "\n");
        var publishing = Regex.Match(index, @"^- \[WSUS publishing\]\(core/wsus-publishing\.md\): (.+)$", RegexOptions.Multiline).Groups[1].Value;
        var updates = Regex.Match(index, @"^- \[WSUS Updates and Catalog Import\]\(core/wsus-updates\.md\): (.+)$", RegexOptions.Multiline).Groups[1].Value;

        Assert.Contains("certificate trust", publishing);
        Assert.DoesNotContain("certificate trust", updates);
        Assert.Contains("clean up", updates);
    }

    [Fact]
    public void TheTrustOfTheCertificateIsOnThePublishingPageAndNotOnTheUpdatesPage()
    {
        Assert.Contains("### Prepare the signing certificate", Page("wsus-publishing.md"));
        Assert.DoesNotContain("### Prepare the signing certificate", Page("wsus-updates.md"));
    }

    [Fact]
    public void TheUnreleasedSectionOfTheChangelogHasOneShortSentenceForEachChangeOfTheUpdateLife()
    {
        var text = File.ReadAllText(Repo("CHANGELOG.md")).Replace("\r\n", "\n");
        // The release workflow renames Unreleased to the version, so the section has no fixed name. It is the oldest section that names Clean Up Server: the
        // release that added the update life. A later release that names the button again (a fix) stands above it and is not this section.
        var sections = text.Split("\n## [", StringSplitOptions.None).Skip(1).ToList();
        var section = sections.LastOrDefault(s => s.Contains("Clean Up Server", StringComparison.Ordinal));
        Assert.True(section is not null, "No section of the changelog names Clean Up Server.");
        var bullets = section!.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..].Trim()).ToList();

        foreach (var key in new[] { "Clean Up Server", "Expire Superseded", "Revision", "deadline", "command line", "folder", "Revise" })
            Assert.Contains(bullets, l => l.Contains(key, StringComparison.Ordinal));
        Assert.All(bullets, line =>
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(words.Length <= 15, $"{words.Length} words: {line}");
            Assert.EndsWith(".", line);
            Assert.DoesNotMatch(@"\.(cs|ps1|xaml|md|json)\b", line);
        });
    }
}
