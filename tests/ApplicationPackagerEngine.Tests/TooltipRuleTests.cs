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
///     property must use Converter={StaticResource TipText} with a ConverterParameter that is the default text (or a format with {0}
///     and a "|text when empty" part: a format with no such part would write "this value" into the tip, so it is refused), and a
///     FallbackValue that equals the default text. A path that cannot resolve (SelectedProfile is null) skips the converter, and
///     only FallbackValue then gives a tip. The view-model properties that feed a tip (EditTooltip, RemoveTooltip, PromoteReason, and
///     so on) never return null or white space: the view-model tests read them on a default view model. A button that is off gives
///     the reason it is off (no selection, a run that writes), not the text of what it does when it can act. A tip in an element form
///     (a ToolTip element with a TextBlock that holds a binding) is refused: the style trigger reads the content once and does not read
///     it again when the bound text changes. A tip in an element form with StringFormat is refused too (StringFormat does not apply
///     to an object-typed tip, and the help text of the automation peer then reads empty): use TipText with a format.
///  5. Disabled controls. A disabled control shows its tip, because TipDefaults sets ShowOnDisabled to true for every framework element
///     and every content element (Hyperlink, Run). EveryControlShowsItsTipWhileItIsOff and AHyperlinkAndEveryOtherContentElement...
///     read the default of each kind. TheAppRegistersTheTipDefaultsWhenItStarts reads App.OnStartup, so the call cannot go without a
///     red test. Register is idempotent and per process, so the order of the tests does not matter.
///  6. Wording. A literal tip (in XAML, in a C# ToolTip or Tooltip assignment of the UI project, in the engine and the view models when
///     a XAML tip binds to the member, in a tip parameter of a helper such as Item(header, id, glyph, tip), and in a member that ends in
///     Tip or ToolTip) has 5 to 25 words, does not repeat its label, and speaks in the third person.
///     Word form (TooltipScanner.WordFormProblems): the first word ends in s (Shows, Opens, Removes), or it is one of the words in
///     TooltipScanner.StartWords (Select, Enter, Choose, Type on an input control, and the nouns and names that start a description of
///     a value: The, Name, ID, Default, WSUS ...). Any other first word is an instruction ("Go back", "Raise an alert", "Look up"), so
///     the list of verbs is open: a new verb needs no entry. A verb in s that is no descriptive verb, with "of" as the second or third
///     word ("Queries ID of the saved query"), is a noun phrase with a false verb and is refused. After the first verb, "and" does not
///     join a base verb with an object ("Saves the list and reload the grid").
///     Control kind (ValueControlProblems): a text box, a password box, a number box, a list, a combo box and a column header hold or
///     show a value. Their tip starts with a descriptive verb (Shows, Holds, Lists, Sets, Names, Gives, Counts, Filters, Searches,
///     Narrows, Limits, Chooses, Selects, Picks) or with a noun. A verb that names the action of a button (Edits, Pastes, Installs,
///     Updates) is a false verb there. The list in TooltipScanner.ImperativeVerbs still gives the better message for a base verb.
///     A fragment such as "Select to ..." or "Double-select ..." is not allowed. It does not use a word that the style of the
///     product replaces: click (write select), log in (write sign in), MECM or MCM (write ConfigMgr), e.g., i.e., etc., filler words,
///     machine, pull and an exclamation mark.
///  7. Column headers (decision). A DataGrid column header needs a tip when it is not self-describing: an empty or glyph-only header,
///     or a header with an acronym of two or more capitals (for example CVE, DP, KB). A header with plain words (Name, Status, Version)
///     is its own description and stays exempt: a tip that repeats the header would break rule 6. A HeaderStyle in a grid that uses
///     Mk.Grid must be based on Mk.GridHeader, or the column loses the header look of the grid (CheckHeaderBase).
///  8. Code. A control that code-behind creates (new Button, new MenuItem, and so on) gets a ToolTip in its initializer or on every
///     path of the code that follows (a ternary in the initializer counts, a tip inside one branch of an if does not). The scan reads the
///     UI project and the engine project (ApplicationPackagerEngine): an engine member is a tip when a TipText binding of the UI reads it.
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

    [Theory]
    [InlineData("Queries rules of the selected collection.")]
    [InlineData("Includes rules of the selected collection.")]
    [InlineData("Queries ID of the saved query on the site, for example XYZ00001.")]
    [InlineData("Installs date of the selected installed application, as its key holds it.")]
    [InlineData("Uninstalls command of the selected installed application.")]
    [InlineData("Installs location of the selected installed application.")]
    public void ANounPhraseWithAFalseVerbIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("TextBox", "Edits the PowerShell script that the step runs on the device now.")]
    [InlineData("TextBox", "Pastes the update IDs or catalog links to import into the list.")]
    [InlineData("ListBox", "Queries rules that the selected collection holds.")]
    [InlineData("ColumnHeader", "Queries ID of the saved query on the site.")]
    [InlineData("ComboBox", "Updates channel that the M365 Apps packagers use for each build.")]
    public void ATextBoxAListAndAColumnDoNotStartWithTheActionWordOfAButton(string kind, string tip) => Assert.NotEmpty(TooltipScanner.ValueControlProblems(kind, tip));

    [Theory]
    [InlineData("TextBox", "Holds the update IDs or catalog links to import, one or more per line.")]
    [InlineData("ListBox", "Lists the query rules of the selected collection. Select a rule to work with it.")]
    [InlineData("ComboBox", "Chooses the update channel that the M365 Apps packagers use.")]
    [InlineData("TextBox", "Enter the name of the profile in the box.")]
    [InlineData("Button", "Edits the PowerShell script that the step runs on the device now.")]
    [InlineData("NumberBox", "Days that a version check stays valid before the app asks again.")]
    public void ADescriptiveTipOnAValueControlPasses(string kind, string tip) => Assert.Empty(TooltipScanner.ValueControlProblems(kind, tip));

    [Theory]
    [InlineData("Lists the query rules of the selected collection. Select a rule to work with it.")]
    [InlineData("Shows the install date of the selected installed application, as its uninstall key holds it.")]
    [InlineData("Holds the update IDs or catalog links to import, one or more per line.")]
    [InlineData("Shows the update channel that the M365 Apps, Project and Visio packagers use.")]
    [InlineData("Opens the editor for the selected collection.")]
    [InlineData("Select the registry hive that holds the key.")]
    [InlineData("Enter the name of the profile in the box.")]
    public void ATipThatDescribesTheControlPassesTheWordForm(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Go back to the page that you came from.")]
    [InlineData("Raise an alert when the check finds a fault.")]
    [InlineData("Look up the ConfigMgr version of each checked application.")]
    [InlineData("Uncheck the box to keep the collection in the list.")]
    [InlineData("Continue with the collection that the list shows now.")]
    [InlineData("Switch to the site that the list shows now.")]
    public void AnInstructionThatIsNotInTheClosedVerbListIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Saves the list and reload the grid of the App Packager.")]
    [InlineData("Closes the window and write nothing to the site.")]
    public void AThirdPersonVerbJoinedToABaseVerbIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Fact]
    public void ATipFromAnEngineStringOrAMemberThatTheXamlBindsIsScanned()
    {
        var root = Path.Combine(Path.GetTempPath(), "q222-scan-" + Guid.NewGuid().ToString("N"));
        var ui = Path.Combine(root, "ApplicationPackagerUI");
        var engine = Path.Combine(root, "ApplicationPackagerEngine");
        Directory.CreateDirectory(ui);
        Directory.CreateDirectory(engine);
        try
        {
            File.WriteAllText(Path.Combine(ui, "P.xaml"), "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button ToolTip=\"{Binding NoteText, Converter={StaticResource TipText}, ConverterParameter='Shows the note of the page.', FallbackValue='Shows the note of the page.'}\"/><Button ToolTip=\"{Binding PublishAllToolTip, Converter={StaticResource TipText}, ConverterParameter='Shows the plan of the page.', FallbackValue='Shows the plan of the page.'}\"/></Page>");
            File.WriteAllText(Path.Combine(ui, "M.cs"), "class M { public string NoteText => \"Press Ctrl+Tab to leave the editor.\"; }");
            File.WriteAllText(Path.Combine(engine, "S.cs"), "class S { void F() { var s = new State { PublishAllToolTip = \"Stage every checked app for the site.\" }; } }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File == "M.cs");
            Assert.Contains(found, o => o.File.EndsWith("S.cs", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ATipElementWithABindingAndABindingWithoutAFallbackAreRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "q222-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "P.xaml"), """
                <Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                  <StackPanel>
                    <Button Content="A"><Button.ToolTip><TextBlock Text="{Binding X}"/></Button.ToolTip></Button>
                    <Button Content="B" ToolTip="{Binding SelectedProfile.Name, Converter={StaticResource TipText}, ConverterParameter='Profile that the editor holds: {0}|Chooses the profile that the editor holds.'}"/>
                    <Button Content="C" ToolTip="{Binding Name, Converter={StaticResource TipText}, ConverterParameter='Goes back to {0} in the browser.'}"/>
                    <Button Content="D" ToolTip="{Binding SelectedProfile.Name, Converter={StaticResource TipText}, ConverterParameter='Profile that the editor holds: {0}|Chooses the profile that the editor holds.', FallbackValue='Chooses the profile that the editor holds.'}"/>
                  </StackPanel>
                </Page>
                """);
            var (found, _) = TooltipScanner.ScanXaml(root);
            Assert.Contains(found, o => o.Reason.Contains("holds a binding"));
            Assert.Contains(found, o => o.Reason.Contains("FallbackValue"));
            Assert.Contains(found, o => o.Reason.Contains("no text for an empty value"));
            Assert.DoesNotContain(found, o => o.Line == 6);
        }
        finally { Directory.Delete(root, true); }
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
