using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A search or filter box that updates its list on every key press makes the window jerk while the user types. Each such box waits
/// until the user stops typing.
/// </summary>
public sealed class SearchBoxDelayTests
{
    private static readonly Regex FilterBinding =
        new(@"\{Binding\s+(?:Path=)?[A-Za-z.]*(?:Filter|Search)[A-Za-z]*\s*,[^}]*UpdateSourceTrigger=PropertyChanged[^}]*\}", RegexOptions.Compiled);

    private static readonly Regex Wait = new(@"Delay=[1-9][0-9]*", RegexOptions.Compiled);

    /// <summary>
    /// These boxes bind the text at once because their view model already waits before it filters (a second wait would double the
    /// delay and leave an export with a stale filter).
    /// </summary>
    private static readonly string[] BoundAtOnce = ["PivotsResultsPanel.xaml", "SiteHygienePage.xaml"];

    [Fact]
    public void EverySearchAndFilterBoxWaitsForTheEndOfTyping()
    {
        var ui = Path.Combine(CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");
        var wrong = new List<string>();
        var waiting = 0;
        foreach (var file in Directory.EnumerateFiles(ui, "*.xaml", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            foreach (Match m in FilterBinding.Matches(File.ReadAllText(file)))
            {
                if (Wait.IsMatch(m.Value)) { waiting++; continue; }
                if (!BoundAtOnce.Contains(name)) wrong.Add(Path.GetRelativePath(ui, file) + ": " + m.Value);
            }
        }
        Assert.True(wrong.Count == 0, "A search box without Delay: " + string.Join("; ", wrong));
        // The scan must find the boxes: a changed folder or pattern would otherwise pass with nothing checked.
        Assert.True(waiting >= 24, "The scan found only " + waiting + " boxes with a delay.");
    }
}
