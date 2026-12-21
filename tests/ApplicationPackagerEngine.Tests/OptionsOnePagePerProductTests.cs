using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// One product, one page in Options (Q-254). Citrix Workspace App had two pages, one for the install switches and one for the updates and the policy.
/// Both are one page now, and no product has two pages. The tests read the page markup and the settings model, so they need no window.
/// </summary>
public sealed class OptionsOnePagePerProductTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Mock = "clr-namespace:ApplicationPackagerUI.Controls.Mock";

    private static string PagePath() => Path.Combine(CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI", "Views", "Pages", "SettingsPage.xaml");

    private static XDocument Page() => XDocument.Load(PagePath());

    private static List<XElement> Leaves() => Page().Descendants(Presentation + "TreeViewItem").Where(i => i.Attribute("Tag") is not null).ToList();

    private static XElement PageOf(string id) => Page().Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "page_" + id);

    /// <summary>The names that the products of Options go by. A name that two pages carry is a product with two pages.</summary>
    private static readonly string[] ProductNames = ["Citrix", "M365", "Microsoft 365", "Office", "Visio", "Project", "Intune", "WSUS", "ConfigMgr", "GitHub", "Chrome", "Adobe"];

    [Fact]
    public void CitrixIsOnePageWithOneEntryInTheTree()
    {
        var citrix = Leaves().Where(l => ((string)l.Attribute("Header")!).Contains("Citrix", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Single(citrix);
        Assert.Equal("citrix", (string)citrix[0].Attribute("Tag")!);
        Assert.Equal("nav_citrix", (string?)citrix[0].Attribute("AutomationProperties.AutomationId"));
    }

    [Fact]
    public void NoNameOfTheFormerSecondCitrixPageIsLeft()
    {
        var text = File.ReadAllText(PagePath());

        Assert.DoesNotContain("citrixpolicy", text);
        Assert.DoesNotContain("Citrix Updates and Policy", text);
        Assert.DoesNotContain("nav_citrixpolicy", text);
        Assert.DoesNotContain("page_citrixpolicy", text);
    }

    [Fact]
    public void NoFileOfTheRepositoryNamesTheFormerSecondCitrixPage()
    {
        var root = CatalogServiceTests.RepositoryRoot();
        var self = Path.GetFileName(typeof(OptionsOnePagePerProductTests).Name + ".cs");
        var hits = new List<string>();
        foreach (var folder in new[] { "src", "tests", "tools" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".cs" or ".xaml" or ".ps1" or ".md" or ".psm1")) continue;
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
                if (Path.GetFileName(file) == self) continue;
                var text = File.ReadAllText(file);
                if (text.Contains("citrixpolicy", StringComparison.OrdinalIgnoreCase) || text.Contains("Citrix Updates and Policy", StringComparison.Ordinal))
                    hits.Add(Path.GetRelativePath(root, file));
            }

        Assert.True(hits.Count == 0, "These files name the former page: " + string.Join(", ", hits));
    }

    [Fact]
    public void EveryCitrixSwitchOfTheSettingsModelIsBoundOnTheOneCitrixPage()
    {
        var bound = Regex.Matches(PageOf("citrix").ToString(), @"\{Binding (CwaSwitches\.[A-Za-z0-9_.]+)").Select(m => m.Groups[1].Value).ToHashSet();
        var expected = new List<string>();
        foreach (var group in typeof(CitrixWorkspaceSwitches).GetProperties())
            foreach (var property in group.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                expected.Add($"CwaSwitches.{group.Name}.{property.Name}");

        Assert.True(expected.Count >= 41, "The model lost switches: " + expected.Count);
        var missing = expected.Where(e => !bound.Contains(e)).ToList();
        Assert.True(missing.Count == 0, "These Citrix switches are not on the Citrix page: " + string.Join(", ", missing));
    }

    [Fact]
    public void ThePreviewAndItsTextAreOnTheOneCitrixPage()
    {
        var page = PageOf("citrix").ToString();

        Assert.Contains("{Binding PreviewCwaCommand}", page);
        Assert.Contains("{Binding CwaPreview}", page);
    }

    [Fact]
    public void TheCitrixPageHoldsEveryFormerSectionWithATitleCaseHeader()
    {
        var headers = PageOf("citrix").Descendants(Presentation + "TextBlock").Concat(PageOf("citrix").Descendants(Mock + "TrackedText"))
            .Where(t => ((string?)t.Attribute("Style"))?.Contains("Header") == true).Select(t => (string)t.Attribute("Text")!).ToList();

        foreach (var section in new[] { "Citrix Workspace App", "Store", "Installation", "Plugins", "Components", "Updates and Telemetry", "Store Policy", "HDX Features and Display" })
            Assert.Contains(section, headers);
        var problems = headers.Select(h => (Heading: h, Problem: TitleCaseRule.Problem(h))).Where(x => x.Problem is not null).Select(x => $"'{x.Heading}': {x.Problem}").ToList();
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void EveryInputOfTheCitrixPageHasATooltipAndAName()
    {
        var page = PageOf("citrix");
        var inputs = page.Descendants().Where(e => e.Name.LocalName is "CheckBox" or "ComboBox" or "Button" or "TextBox").ToList();
        Assert.True(inputs.Count >= 42, "The page lost inputs: " + inputs.Count);
        var without = inputs.Where(e => e.Attribute("ToolTip") is null).Select(Describe).ToList();
        var unnamed = inputs.Where(e => e.Attribute("AutomationProperties.Name") is null && e.Attribute("Content") is null).Select(Describe).ToList();

        Assert.True(without.Count == 0, "These inputs have no tooltip: " + string.Join(", ", without));
        Assert.True(unnamed.Count == 0, "These inputs have no automation name: " + string.Join(", ", unnamed));
    }

    private static string Describe(XElement e) => e.Name.LocalName + " " + ((string?)e.Attribute("Content") ?? (string?)e.Attribute("AutomationProperties.Name") ?? (string?)e.Attribute("Text"));

    [Fact]
    public void NoProductHasTwoPagesInOptions()
    {
        var leaves = Leaves().Select(l => (Id: (string)l.Attribute("Tag")!, Header: (string)l.Attribute("Header")!)).ToList();
        var problems = new List<string>();
        foreach (var name in ProductNames)
        {
            var pages = leaves.Where(l => Regex.IsMatch(l.Header, @"\b" + Regex.Escape(name) + @"\b", RegexOptions.IgnoreCase)).Select(l => l.Id).ToList();
            if (pages.Count > 1) problems.Add($"{name}: {string.Join(", ", pages)}");
        }

        // The first word of a page name groups the pages of one product. "Application" and "Install" name a kind of setting, not a product.
        foreach (var group in leaves.GroupBy(l => l.Header.Split(' ')[0]).Where(g => g.Count() > 1 && g.Key is not ("Application" or "Install")))
            problems.Add($"{group.Key}: {string.Join(", ", group.Select(g => g.Id))}");

        Assert.True(problems.Count == 0, "These products have more than one page: " + string.Join("; ", problems));
    }

    [Fact]
    public void EveryPageOfTheApplicationsGroupNamesADifferentSubject()
    {
        var group = Page().Descendants(Presentation + "TreeViewItem").Single(i => (string?)i.Attribute("Header") == "Applications");
        var headers = group.Elements(Presentation + "TreeViewItem").Select(i => (string)i.Attribute("Header")!).ToList();

        Assert.Equal(headers.Count, headers.Distinct().Count());
        Assert.Contains("Citrix Workspace App", headers);
        Assert.Contains("M365 Apps", headers);
        Assert.DoesNotContain(headers, h => h.StartsWith("Citrix", StringComparison.Ordinal) && h != "Citrix Workspace App");
    }
}
