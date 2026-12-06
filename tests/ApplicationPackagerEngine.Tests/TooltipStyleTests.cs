using System.Xml.Linq;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222: a tip that is bound to a text which is empty at run time must not open as an empty box. The tooltip style of the app hides
/// a tip whose content is the empty string. The scan of <see cref="TooltipRuleTests"/> cannot read a bound text, so this style is the
/// guard for the bound tips.
/// </summary>
public sealed class TooltipStyleTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void TheTooltipStyleHidesATipWhoseTextIsEmpty()
    {
        var path = Path.Combine(TooltipScanner.UiRoot(), "Views", "Styles", "ToolTips.xaml");
        var style = XDocument.Load(path).Descendants(Presentation + "Style").Single(s => ((string?)s.Attribute("TargetType") ?? "").Contains("ToolTip", StringComparison.Ordinal));
        var trigger = style.Descendants(Presentation + "DataTrigger").Single(t => ((string?)t.Attribute("Value")) == "True" && ((string?)t.Attribute("Binding") ?? "").Contains("Content", StringComparison.Ordinal)
            && ((string?)t.Attribute("Binding") ?? "").Contains("TipIsEmpty", StringComparison.Ordinal));
        var setter = Assert.Single(trigger.Elements(Presentation + "Setter"));
        Assert.Equal("Visibility", (string?)setter.Attribute("Property"));
        Assert.Equal("Collapsed", (string?)setter.Attribute("Value"));
    }

    [Fact]
    public void TheTooltipStyleIsMergedIntoTheApp()
    {
        var app = XDocument.Load(Path.Combine(TooltipScanner.UiRoot(), "App.xaml"));
        Assert.Contains(app.Descendants(Presentation + "ResourceDictionary"), d => ((string?)d.Attribute("Source"))?.EndsWith("Views/Styles/ToolTips.xaml", StringComparison.Ordinal) == true);
    }
}
