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
///     Word form (TooltipScanner.WordFormProblems). The first word ends in s (Shows, Opens, Removes) and not in ss when it is one of the
///     verbs Bypass, Dismiss, Focus, Process, Access, Compress, Address, Pass and Discuss followed by a determiner or an object (a noun such
///     as "Progress of" or "Access token" passes). Or it is a function word (The, For, When, All ...), an -ing word that is no base verb
///     ("Bring the ..." is refused), an acronym, a capitalized name, or a noun in TooltipScanner.AllowedNouns (Name, Date, Port ...).
///     Any other first word has no third-person form and is an instruction or a participle ("Hit Enter", "Navigate to", "Ensure that",
///     "Note that", "Do not close", "Used when"): it is refused. A determiner after a word only flags it and never exempts it.
///     In every sentence, "and" does not join a base verb with the words before it ("Copies the name to the clipboard and close the
///     window"): the clause of "and" is checked (after the last comma, semicolon or colon): a marker (to, can, may, will, you, then, or, if, when ...) excuses it only when a base verb follows the marker ("to filter the list and sort it" passes, "to disk and reload it" and "or path and reload it" are refused). A capitalized name before "and" ("with Save and open in Workbench") is an entry name and passes. The first word of a tip that ends in ed, est, ly or ing is no proof of a noun: a participle or an adverb must be in TooltipScanner.ParticipleOrAdverb, and Request, Suggest, Reply, Supply, Embed, Report and Share are verbs. A bound member is checked
///     against the XAML control kind that binds it (StatusFilterToolTip is the tip of a ComboBox), also its interpolated text, and
///     every literal of a joined tip (a + b) is checked. A tip in a chrome template is checked for the text rules (not the kind rules).
///     The words tick, ticks, ticked and untick are refused (write select), and so are checked, unchecked and uncheck for a check box (write selected, cleared, clear; "Check ConfigMgr" is a button name and passes). login, log-in and logon are refused (write sign in; SQL login and Windows login are nouns of SQL Server and pass). "per machine", "per-machine" and "machine scope" are allowed (LX-004), and so are right-click and double-click (LX-022). The console is "ConfigMgr console": Console with a capital and "Configuration Manager console" are refused in a tip, and TooltipReview6Tests checks every text of the program (also raw and multi-line strings, XAML and the scripts) for the same spelling (LX-010: ConfigMgr in prose; a tip is no document) and the first mention of the console in the prose of each doc page for the full name Configuration Manager console (LX-010, LX-014). "then" in front of a base verb ("Saves the list, then reload it") is refused; only a modal in front of it ("so that you can then reload it") passes.
///     A verb in s that is no descriptive verb, with "of" as the second or third word
///     ("Queries ID of the saved query") or with the, a property noun and "of" ("Installs the date of the application"), is a noun phrase
///     with a false verb. "all of", "one of" and "each of" are quantities and pass ("Removes all of the rows").
///     Select, Enter, Choose and Type (InputWordProblems) start a tip only on a TextBox, ComboBox, DatePicker, NumberBox, ListBox or
///     PasswordBox. A button, a menu item, a header, any other element and a string in code state what the control does instead.
///     Every element with a tip is checked, not only the control kinds: GridSplitter, TextBlock, Border and a column header that needs no
///     tip (L11).
///     Control kind (ValueControlProblems): a text box, a password box, a number box, a list, a combo box and a column header hold or
///     show a value. Their tip starts with a descriptive verb (Shows, Holds, Lists, Sets, Names, Gives, Counts, Filters, Searches,
///     Narrows, Limits, Chooses, Selects, Picks) or with a noun. A combo box is a list to select from, so its tip starts with Sets,
///     Chooses or Lists, not with Shows or Holds. A verb that names the action of a button (Edits, Pastes, Installs,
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
///     UI project and the engine project (ApplicationPackagerEngine): an engine member is a tip when a TipText binding of the UI reads it,
///     or when code of the UI hands it to a control (label.ToolTip = param.Tooltip). A method of the engine that a view model calls to
///     fill a bound tip (PublishAllToolTip = PublishAllState.For(...)) has every string of its return tuples scanned. A left-hand name that ends in Tip, ToolTip, Hint or
///     Reason counts, also a private field that no XAML reads (_publishAllBaseTip): TooltipScanner.TipSourceTypes is tested on the real view models. A string member or method of the UI project
///     with Tip or ToolTip as a word of its name (ExportCheckResultsTipFor) is scanned: TooltipScanner.IsTipMemberName.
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
    [InlineData("Hit Enter to run the search of the page.")]
    [InlineData("Navigate to the page that you want to see.")]
    [InlineData("Toggle between the two views of the list.")]
    [InlineData("Hover over the row to see the details.")]
    [InlineData("Scroll to the end of the list of rows.")]
    [InlineData("Ensure that the share exists on the site.")]
    [InlineData("Note that the check needs the console.")]
    [InlineData("Do not close the window during a run.")]
    [InlineData("Be sure that the share exists on the site.")]
    [InlineData("Hide columns that you do not need in the grid.")]
    [InlineData("Right-click anywhere in the grid to open the menu.")]
    [InlineData("Frobnicate everything in the list of rows now.")]
    [InlineData("Reveal hidden columns in the grid of the page.")]
    [InlineData("Bring the list back to the first row of the page.")]
    public void AnInstructionThatNoListHoldsIsRefusedBecauseItHasNoThirdPersonForm(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Saves the list and reload the grid of the App Packager.")]
    [InlineData("Closes the window and write nothing to the site.")]
    public void AThirdPersonVerbJoinedToABaseVerbIsRefused(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Time of day that the scheduled check runs on the site.")]
    [InlineData("Port that the administration service listens on at the site.")]
    [InlineData("Number of days that a version check stays valid in the cache.")]
    [InlineData("Tenant ID of the Entra directory that the app signs in to.")]
    [InlineData("Server that holds the update catalog for the site.")]
    [InlineData("Label that the report shows for the selected application.")]
    public void ANounThatStartsATipNeedsNoEntryInAList(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Reveal the hidden columns of the list in the grid.")]
    [InlineData("Hide it from the list of applications on the site.")]
    [InlineData("Reload them from the site when the list changes.")]
    [InlineData("Uncheck the box to keep the collection in the list.")]
    public void AnImperativeThatNoListHoldsIsRefusedByTheDeterminerAfterIt(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Bypass the prompt that the installer shows at the start.")]
    [InlineData("Dismiss the message that the page shows after a save.")]
    [InlineData("Focus the search box of the page when it opens.")]
    [InlineData("Process the checked applications one by one on the site.")]
    [InlineData("Access the files of the selected application on the share.")]
    [InlineData("Compress the content of the package before it is sent.")]
    [InlineData("Address the finding that the check reports in the plan.")]
    [InlineData("Pass /qn to the MSI that the setup runs on the device.")]
    [InlineData("Discuss the open items of the plan with the owner.")]
    public void AFirstWordThatEndsInSsIsAnInstruction(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Installs the date of the selected installed application.")]
    [InlineData("Queries the ID of the saved query on the site.")]
    [InlineData("Queries ID of the saved query on the site.")]
    [InlineData("Installs the location of the selected installed application.")]
    public void ANounPhraseWithAFalseVerbIsRefusedWithAndWithoutTheArticle(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Removes all of the rows that the filter shows in the grid.")]
    [InlineData("Removes one of the checked rows from the list of the page.")]
    [InlineData("Removes the rows of the selected list from the page.")]
    [InlineData("Deletes each of the checked collections from the site.")]
    public void ARealVerbWithAQuantityOrANounBeforeOfPasses(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Saves the list and reload it from the site.")]
    [InlineData("Saves the list and reload them from the site.")]
    [InlineData("Closes the window. Saves the list and reload now.")]
    [InlineData("Saves the settings. Closes the window and write nothing to disk.")]
    [InlineData("Copies the name to the clipboard and close the window.")]
    [InlineData("Saves the list to the site and reload the grid.")]
    public void AnAndBaseVerbIsRefusedInEverySentence(string tip) => Assert.NotEmpty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Holds the name and filter of the saved query on the site.")]
    [InlineData("Shows the name and path to the log file of the install run.")]
    [InlineData("Opens the page for the name and the version of the update.")]
    public void AnAndWordThatIsFollowedByToOfOrForPasses(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Button", "Select the Download Root folder for the app.")]
    [InlineData("MenuItem", "Select an image file for the icon of the package.")]
    [InlineData("ColumnHeader", "Select EXE or MSI to set the type of the installer.")]
    [InlineData("TextBlock", "Choose an object to see its details in the pane.")]
    [InlineData(null, "Select EXE or MSI to set the type of the installer.")]
    [InlineData("GridSplitter", "Enter a value to change the height of the pane.")]
    public void SelectEnterChooseAndTypeStartATipOnlyOnAnInputControl(string? kind, string tip) => Assert.NotEmpty(TooltipScanner.InputWordProblems(kind, tip));

    [Theory]
    [InlineData("TextBox", "Enter the name of the profile in the box.")]
    [InlineData("ComboBox", "Select the update channel that the packagers use.")]
    [InlineData("DatePicker", "Select the date that the check starts on.")]
    [InlineData("NumberBox", "Enter the number of days that a check stays valid.")]
    [InlineData("ListBox", "Select a rule to work with it in the editor.")]
    [InlineData("PasswordBox", "Enter the client secret of the app registration.")]
    [InlineData("Button", "Opens the folder picker for the Download Root folder.")]
    public void AnInputControlMayStartWithAnInputWord(string kind, string tip) => Assert.Empty(TooltipScanner.InputWordProblems(kind, tip));

    [Theory]
    [InlineData("Shows the update channel that the M365 Apps packagers use.")]
    [InlineData("Holds the update channel that the M365 Apps packagers use.")]
    public void AComboBoxIsAListToSelectFromAndDoesNotStartWithShowsOrHolds(string tip) => Assert.NotEmpty(TooltipScanner.ValueControlProblems("ComboBox", tip));

    [Fact]
    public void ASetsTipOnAComboBoxPassesAndAShowsTipOnATextBoxPasses()
    {
        Assert.Empty(TooltipScanner.ValueControlProblems("ComboBox", "Sets the update channel that the M365 Apps packagers use."));
        Assert.Empty(TooltipScanner.ValueControlProblems("TextBox", "Shows the update channel that the M365 Apps packagers use."));
    }

    private static string TempRoot(out string ui, out string engine)
    {
        var root = Path.Combine(Path.GetTempPath(), "q222-scan-" + Guid.NewGuid().ToString("N"));
        ui = Path.Combine(root, "ApplicationPackagerUI");
        engine = Path.Combine(root, "ApplicationPackagerEngine");
        Directory.CreateDirectory(ui);
        Directory.CreateDirectory(engine);
        return root;
    }

    [Fact]
    public void ThePublishAllTuplesAndTheStringsOfAMethodThatFillsABoundTipAreScanned()
    {
        // M1 of the second delta review: the tip of a disabled Review publish came from return (false, "...", "") of PublishAllState, which the scan did not read.
        var root = TempRoot(out var ui, out var engine);
        try
        {
            File.WriteAllText(Path.Combine(ui, "P.xaml"), "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button Content=\"A\" ToolTip=\"{Binding PublishAllToolTip, Converter={StaticResource TipText}, ConverterParameter='Shows the plan of the page.', FallbackValue='Shows the plan of the page.'}\"/></Page>");
            File.WriteAllText(Path.Combine(ui, "VM.cs"), "class VM { void F() { (IsAvailable, PublishAllToolTip, _target) = PublishAllState.For(readiness); } public string PublishAllToolTip { get; set; } }");
            File.WriteAllText(Path.Combine(engine, "S.cs"), "static class PublishAllState { public static (bool, string, string) For(int x) { if (x == 0) return (false, \"Review publish: no system is in use.\", \"\"); return (true, \"Shows the plan to publish the selected applications in one run.\", \"t\"); } }");
            File.WriteAllText(Path.Combine(engine, "Other.cs"), "static class Other { public static (bool, string) For(int x) { return (false, \"Review publish: not scanned.\"); } }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File.EndsWith("S.cs", StringComparison.Ordinal) && o.Id.Contains("Review publish: no system"));
            Assert.DoesNotContain(found, o => o.File.EndsWith("Other.cs", StringComparison.Ordinal));
            Assert.DoesNotContain(found, o => o.Id.StartsWith("Shows the plan", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ATooltipPropertyOfTheEngineThatTheUiHandsToAControlIsScanned()
    {
        // M2 of the second delta review: InstallerSettingsGenerator holds Tooltip = "..." that the panel hands to label.ToolTip = param.Tooltip.
        var root = TempRoot(out var ui, out var engine);
        try
        {
            File.WriteAllText(Path.Combine(ui, "Panel.cs"), "class Panel { void F(Param param, Label label) { label.ToolTip = param.Tooltip; } }");
            File.WriteAllText(Path.Combine(engine, "G.cs"), "class G { static P[] All = [ new P { Key = \"Quiet\", Tooltip = \"Run installer with no UI (/qn)\" }, new P { Key = \"Ok\", Tooltip = \"Runs the installer with no UI. The switch /qn does this.\" } ]; }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.File.EndsWith("G.cs", StringComparison.Ordinal) && o.Id.StartsWith("Run installer", StringComparison.Ordinal));
            Assert.DoesNotContain(found, o => o.Id.StartsWith("Runs the installer", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ATipOnASplitterATextAndAPlainHeaderFollowsTheTextRules()
    {
        // L11 of the second delta review: tips on elements that are no control kind, and on a header that needs no tip, were never read.
        var root = Path.Combine(Path.GetTempPath(), "q222-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "P.xaml"), """
                <Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                  <Grid>
                    <GridSplitter ToolTip="Drag, or press the arrow keys to change the height."/>
                    <TextBlock Text="Detail" ToolTip="Select an object to see the details of it."/>
                    <Border ToolTip="Shows the border of the card around the details."/>
                    <DataGrid><DataGrid.Columns><DataGridTextColumn Header="Name"><DataGridTextColumn.HeaderStyle><Style TargetType="DataGridColumnHeader"><Setter Property="ToolTip" Value="Select the name of the application."/></Style></DataGridTextColumn.HeaderStyle></DataGridTextColumn></DataGrid.Columns></DataGrid>
                  </Grid>
                </Page>
                """);
            var (found, _) = TooltipScanner.ScanXaml(root);
            Assert.Contains(found, o => o.Kind == "GridSplitter");
            Assert.Contains(found, o => o.Kind == "TextBlock");
            Assert.DoesNotContain(found, o => o.Kind == "Border");
            Assert.Contains(found, o => o.Kind == "ColumnHeader");
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("Address of the server that the check connects to now.")]
    [InlineData("Access token of the signed-in account for the site.")]
    [InlineData("Progress of the run shows in the list for you.")]
    [InlineData("Saving the settings stores the password encrypted for the user.")]
    [InlineData("HttpRegex: a regular expression with one capture group for the version.")]
    [InlineData("ConfigMgr applications that the check finds on the site.")]
    [InlineData("Selected applies to the rows with a selected check box in the grid.")]
    public void ANounThatEndsInSsAndAGerundAndANameAreNoInstruction(string tip) => Assert.Empty(TooltipScanner.WordFormProblems(tip));

    [Theory]
    [InlineData("Tick the box to include that Device Collection in the ring.")]
    [InlineData("Shows the values that you tick in the list of the window.")]
    [InlineData("Shows a box. Untick it to remove the collection from the ring.")]
    public void TheWordTickIsBanned(string tip) => Assert.Contains(TooltipScanner.TextProblems(tip, ""), p => p.Contains("select"));

    [Fact]
    public void ASelectInstructionOnAHeaderStaysFineInTheSecondSentenceAndMachineScopeIsAllowed()
    {
        Assert.Empty(TooltipScanner.TextProblems("Shows a check box in each row. Select it to include that Device Collection.", ""));
        Assert.Empty(TooltipScanner.TextProblems("Sets the per-machine install for all users of the device here.", ""));
        Assert.Empty(TooltipScanner.TextProblems("Sets the machine scope of the install for all users here.", ""));
        Assert.NotEmpty(TooltipScanner.TextProblems("Opens the machine list of the site for the check now.", ""));
        Assert.Empty(TooltipScanner.ValueControlProblems("ComboBox", "Sorts the list by the column that you pick here."));
        Assert.Empty(TooltipScanner.ValueControlProblems("ComboBox", "Switches the view of the list to the one that you pick."));
    }

    [Fact]
    public void ABoundMemberIsCheckedAgainstTheKindOfTheControlThatBindsIt()
    {
        // M2 of the third delta review: StatusFilterToolTip is the live tip of a ComboBox and started with Shows.
        var root = TempRoot(out var ui, out var engine);
        try
        {
            File.WriteAllText(Path.Combine(ui, "P.xaml"), "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ComboBox ToolTip=\"{Binding StatusFilterToolTip, Converter={StaticResource TipText}, ConverterParameter='Filters the list to one status.', FallbackValue='Filters the list to one status.'}\"/><Button ToolTip=\"{Binding RunToolTip, Converter={StaticResource TipText}, ConverterParameter='Shows the plan of the run.', FallbackValue='Shows the plan of the run.'}\"/></Page>");
            File.WriteAllText(Path.Combine(ui, "VM.cs"), "class VM { public string StatusFilterToolTip => $\"Shows every application, or one status. {Count}.\"; public string RunToolTip => \"Shows the plan of the run for the site.\"; }");
            var found = TooltipScanner.ScanCode(ui);
            Assert.Contains(found, o => o.Reason.Contains("ComboBox") && o.Id.StartsWith("Shows every application", StringComparison.Ordinal));
            Assert.DoesNotContain(found, o => o.Id.StartsWith("Shows the plan of the run", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void EveryLiteralOfAJoinedTipIsCheckedAndATipInTheChromeOfATemplateFollowsTheTextRules()
    {
        var root = TempRoot(out var ui, out _);
        try
        {
            File.WriteAllText(Path.Combine(ui, "C.cs"), "class C { void F(Button b, string x) { b.ToolTip = \"Opens the page for the site now.\" + x + \" one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty twentyone twentytwo twentythree twentyfour twentyfive twentysix\"; } }");
            File.WriteAllText(Path.Combine(ui, "T.xaml"), "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ControlTemplate TargetType=\"PasswordBox\"><ToggleButton ToolTip=\"Show or hide the typed characters.\"/></ControlTemplate></ResourceDictionary>");
            Assert.Contains(TooltipScanner.ScanCode(ui), o => o.File == "C.cs" && o.Reason.Contains("maximum"));
            Assert.Contains(TooltipScanner.ScanXaml(ui).Offenders, o => o.File == "T.xaml");
        }
        finally { Directory.Delete(root, true); }
    }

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
                    <Button Content="B" ToolTip="{Binding SelectedProfile.Name, Converter={StaticResource TipText}, ConverterParameter='Shows the profile that the editor holds: {0}|Chooses the profile that the editor holds.'}"/>
                    <Button Content="C" ToolTip="{Binding Name, Converter={StaticResource TipText}, ConverterParameter='Goes back to {0} in the browser.'}"/>
                    <Button Content="D" ToolTip="{Binding SelectedProfile.Name, Converter={StaticResource TipText}, ConverterParameter='Shows the profile that the editor holds: {0}|Chooses the profile that the editor holds.', FallbackValue='Chooses the profile that the editor holds.'}"/>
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
