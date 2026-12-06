namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222: every control the user can hover has a tip that helps. The scan reads the XAML and the C# files of the UI project as text
/// (<see cref="TooltipScanner"/>), so it needs no window and runs in a second.
///
/// THE RULE
///  1. Controls. Every control of the kinds in TooltipScanner.ControlKinds has a tip: Button, ToggleButton, RepeatButton, CheckBox,
///     RadioButton, ComboBox, TextBox, PasswordBox, DatePicker, NumberBox, AutoSuggestBox, SplitButton, DropDownButton, ToggleSwitch,
///     Hyperlink, MenuItem, TreeViewItem, ListBox, ListView, Slider, TabItem, NavigationViewItem, Expander, CardExpander and ListBoxItem.
///     This holds for an icon-only button, a text-only button and every input control, with no exception for a label that "explains
///     itself" (OK, Cancel and Close need a tip too). The kinds in TooltipScanner.ExemptKinds are exempt, each with a stated reason
///     (EveryExemptKindHasAReason): ComboBoxItem, DataGridRow, ProgressBar, ProgressRing and the icons (SymbolIcon, mk:Ico) are parts of
///     a control that has its own tip, or show no text to explain. A control inside a ControlTemplate is part of the chrome of the
///     control that owns the template and is not scanned, except the template parts in TooltipScanner.ChromeTemplateTargets (the
///     sidebar toggle and the window buttons), which the user hovers as a control and which need a tip.
///  2. Where a tip can come from. The ToolTip attribute, a ToolTip property element, ToolTipService.ToolTip, or a style (the Style
///     attribute, a Style child, or the implicit style of the control type in the same file, in Views/Styles or in App.xaml) with a
///     direct ToolTip setter. A setter inside a trigger does not count, a style of another file with the same key does not count, and a
///     tip of the parent element does not count: WPF shows the tip of the control under the pointer. A local tip of {x:Null} or ""
///     on a control that also has a style tip is a fault, because the local value hides the tip of the style.
///  3. Empty. A tip with no text is a fault: an empty or white-space attribute, an empty tip element (also one that holds only an
///     empty TextBlock or ContentControl), a StaticResource or DynamicResource key that is missing or holds an empty string, an
///     x:Static member that is an empty string, and x:Null. ToolTips.xaml hides a tip whose content is empty or white space (also a
///     non-text content that shows nothing), and TooltipStyleTests pins that.
///  4. Bound tips. WPF shows no tip for a null value, and a view-model text can be empty or null at run time. A tip bound to a
///     property must use Converter={StaticResource TipText} with a ConverterParameter that is the default text (or a format with {0},
///     optionally "format|text when empty"), so the tip is never null or empty. The view-model properties that feed a tip (EditTooltip,
///     RemoveTooltip, PromoteReason, and so on) also never return null or white space: the view-model tests read them on a default
///     view model. A tip in an element form with StringFormat is not allowed (StringFormat does not apply to an object-typed tip, and
///     the help text of the automation peer then reads empty): use TipText with a format.
///  5. Disabled controls. A disabled control shows its tip, because TipDefaults sets ShowOnDisabled to true for every control kind
///     (EveryControlShowsItsTipWhileItIsOff reads the default of each kind), so the reason a control is off can be read.
///  6. Wording. A literal tip (in XAML, in a C# ToolTip assignment, in a tip parameter of a helper such as Item(header, id, glyph, tip),
///     in a property that ends in Tip or ToolTip, and in a property that a XAML tip binds to) has 5 to 25 words, does not repeat its
///     label, and uses the third person (Shows, Opens, Removes, not Show, Open, Remove: TooltipScanner.ImperativeVerbs). A fragment
///     such as "Select to ..." or "Double-select ..." is not allowed. Select, Enter, Choose and Type are allowed inside a sentence that
///     tells the user what to do. It does not use a word that the style of the product replaces: click (write select), log in (write
///     sign in), MECM or MCM (write ConfigMgr), e.g., i.e., etc., filler words, machine, pull and an exclamation mark.
///  7. Column headers (decision). A DataGrid column header needs a tip when it is not self-describing: an empty or glyph-only header,
///     or a header with an acronym of two or more capitals (for example CVE, DP, KB). A header with plain words (Name, Status, Version)
///     is its own description and stays exempt: a tip that repeats the header would break rule 6. A HeaderStyle in a grid that uses
///     Mk.Grid must be based on Mk.GridHeader, or the column loses the header look of the grid (CheckHeaderBase).
///  8. Code. A control that code-behind creates (new Button, new MenuItem, and so on) gets a ToolTip in its initializer or on every
///     path of the code that follows (a ternary in the initializer counts, a tip inside one branch of an if does not).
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
        Assert.NotEmpty(TooltipScanner.TextProblems("Click the row to open the menu of the result.", ""));
        Assert.Empty(TooltipScanner.TextProblems("Opens the menu of the result row. Right-click the row to open it.", ""));
    }

    [Fact]
    public void ATipWithAFormatIsAStringAndNeverAnElementWithStringFormat()
    {
        // The AutomationProperties.HelpText of the row fields reads the tip through ToolTipTextConverter, which returns "" for an element.
        // A tip that is a TextBlock with StringFormat therefore left the automation help text empty (Q-222 review, M3).
        var root = Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,
                         @"<[\w:]+\.ToolTip>\s*<TextBlock[^>]*StringFormat", System.Text.RegularExpressions.RegexOptions.Singleline))
                offenders.Add($"{Path.GetRelativePath(root, file)}:{text[..m.Index].Count(c => c == (char)10) + 1}");
        }
        Assert.True(offenders.Count == 0, "A tip with StringFormat in an element: " + string.Join(", ", offenders));
        Assert.Contains("TipText", File.ReadAllText(Path.Combine(root, "Views", "Styles", "AddFlow.xaml")));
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
