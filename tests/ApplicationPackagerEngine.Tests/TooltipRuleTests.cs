namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222: every control the user can hover has a tip that helps. The scan reads the XAML and the C# files of the UI project as text
/// (<see cref="TooltipScanner"/>), so it needs no window and runs in a second.
///
/// THE RULE
///  1. Controls. Every control of these types has a tip: Button, ToggleButton, RepeatButton, CheckBox, RadioButton, ComboBox, TextBox,
///     PasswordBox, DatePicker, NumberBox, AutoSuggestBox, SplitButton, DropDownButton, ToggleSwitch, Hyperlink, MenuItem, TreeViewItem,
///     ListBox, ListView, Slider, TabItem, NavigationViewItem. This holds for an icon-only button, a text-only button and every input
///     control, with no exception for a label that "explains itself" (OK, Cancel and Close need a tip too). A control inside a
///     ControlTemplate is part of the chrome of the control that owns the template and is not scanned.
///  2. Where a tip can come from. The ToolTip attribute, a ToolTip property element, ToolTipService.ToolTip, or a style (the Style
///     attribute, a Style child, or the implicit style of the control type in the same file or in Views/Styles) with a ToolTip setter.
///     A tip of the parent element does not count: WPF shows the tip of the control under the pointer.
///  3. Empty. A tip with no text is a fault: an empty or white-space attribute, an empty tip element, a StaticResource or
///     DynamicResource key that is missing or holds an empty string, an x:Static member that is an empty string, and x:Null. A tip bound
///     to a view-model property is read at run time; ToolTips.xaml hides a tip whose text is empty, and
///     TooltipStyleTests pins that.
///  4. Wording. A literal tip (in XAML or in a C# ToolTip assignment) has 5 to 25 words, does not repeat its label, and does not use a
///     word that the style of the product replaces: click (write select), log in (write sign in), MECM or MCM (write ConfigMgr),
///     e.g., i.e., etc., filler words, machine, pull and an exclamation mark.
///  5. Column headers. A DataGrid column header needs a tip when it is not self-describing: an empty or glyph-only header, or a header
///     with an acronym of two or more capitals (for example CVE, DP, KB). A column header with plain words is its own description.
///  6. Code. A control that code-behind creates (new Button, new MenuItem, and so on) gets a ToolTip in its initializer or a later
///     assignment on its variable.
///
/// ALLOW-LIST. TooltipAllowList.txt holds the controls where a tip makes no sense. One line each: file|control type|identity|reason.
/// An entry that matches no offender fails the test, so the list cannot grow stale.
/// </summary>
public sealed class TooltipRuleTests
{
    private static string TestFolder() => Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "tests", "ApplicationPackagerEngine.Tests");

    private static IEnumerable<string> ListLines(string name) =>
        File.ReadAllLines(Path.Combine(TestFolder(), name)).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));

    private static List<TooltipOffender> All()
    {
        var (xaml, _) = TooltipScanner.ScanXaml();
        return [.. xaml, .. TooltipScanner.ScanCode()];
    }

    private static string Summary(IEnumerable<TooltipOffender> offenders)
    {
        var list = offenders.ToList();
        var perFile = list.GroupBy(o => o.File).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        var nl = Environment.NewLine;
        return $"{list.Count} offenders on {perFile.Count} files:{nl}" + string.Join(nl, perFile.Select(g => $"{g.Count(),4}  {g.Key}")) + nl + nl
            + string.Join(nl, list.OrderBy(o => o.File, StringComparer.Ordinal).ThenBy(o => o.Line).Select(o => o.ToString()));
    }

    /// <summary>The offenders that the allow-list does not name.</summary>
    private static List<TooltipOffender> Failing(List<TooltipOffender> all)
    {
        var allowed = ListLines("TooltipAllowList.txt").Select(l => string.Join("|", l.Split('|').Take(3).Select(p => p.Trim()))).ToHashSet(StringComparer.Ordinal);
        return all.Where(o => !allowed.Contains(o.Key)).ToList();
    }

    [Fact]
    public void TheScanFindsTheControlsOfTheUi()
    {
        var (_, scanned) = TooltipScanner.ScanXaml();
        Assert.True(scanned > 700, $"The scan found {scanned} controls; the control kinds or the folder changed.");
    }

    [Fact]
    public void EveryControlHasATipThatHelps()
    {
        var failing = Failing(All());
        Assert.True(failing.Count == 0, Summary(failing));
    }

    [Fact]
    public void EveryAllowListEntryNamesAControlWithAReason()
    {
        var all = All().Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in ListLines("TooltipAllowList.txt"))
        {
            var parts = line.Split('|');
            Assert.True(parts.Length == 4 && parts[3].Trim().Length >= 10, $"An allow-list entry needs file|type|identity|reason: {line}");
            Assert.True(all.Contains(string.Join("|", parts.Take(3).Select(p => p.Trim()))), $"The allow-list entry matches no offender and must go: {line}");
        }
    }

    [Fact]
    public void EveryExemptKindHasAReason()
    {
        Assert.NotEmpty(TooltipScanner.ExemptKinds);
        foreach (var (kind, reason) in TooltipScanner.ExemptKinds)
            Assert.True(reason.Length >= 30, $"The kind {kind} is exempt without a reason.");
    }

    [Fact]
    public void TheScanRefusesTheFaultsThatItMissedBefore()
    {
        // Each case is a tip that a plain "has a literal text" check lets through.
        Assert.NotEmpty(TooltipScanner.TextProblems("Select to list only the collections that have none.", ""));
        Assert.NotEmpty(TooltipScanner.TextProblems("Double-select one to put it in the query box.", ""));
        Assert.NotEmpty(TooltipScanner.TextProblems("Open the editor for the selected item.", ""));
        Assert.Empty(TooltipScanner.TextProblems("Opens the editor for the selected item.", ""));
        Assert.Empty(TooltipScanner.TextProblems("Select the registry hive that holds the key.", ""));
    }

    [Fact]
    public void TheScannerWritesTheWholeReportOnRequest()
    {
        // Set TOOLTIP_REPORT to a file name in a scratch folder to get the list of every offender, allowed included.
        var path = Environment.GetEnvironmentVariable("TOOLTIP_REPORT");
        if (string.IsNullOrEmpty(path)) return;
        File.WriteAllText(path, Summary(All()));
    }
}
