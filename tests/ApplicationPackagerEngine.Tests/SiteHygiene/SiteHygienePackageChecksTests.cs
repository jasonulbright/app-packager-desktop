using System.Globalization;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Services;
using static ApplicationPackagerEngine.Tests.SiteHygiene.SiteHygieneFixTests;

namespace ApplicationPackagerEngine.Tests.SiteHygiene;

/// <summary>
/// PKG-02 (a package with programs that nothing uses), PKG-03 (a broken run-another-program-first chain) and TSQ-07 (a task sequence that
/// nothing uses): the checks on synthetic site data, then the delete fixes through the real script and the stub site. The clock is the
/// capture time of the CM01 rows.
/// </summary>
public sealed class SiteHygienePackageChecksTests
{
    private static readonly string[] PackageColumns = ["PackageID", "Name", "PackageType", "SourceDate"];
    private static readonly string[] ProgramColumns = ["PackageID", "ProgramName", "ProgramFlags", "DependentProgram", "ActionInProgress"];
    private static readonly string[] SequenceColumns = ["PackageID", "Name", "BootImageID", "ProgramFlags", "SourceDate"];
    private static readonly string[] ReferenceColumns = ["PackageID", "ObjectID"];
    private static readonly string[] StepColumns = ["PackageID", "ObjectID", "Type"];

    private static string Ago(TimeSpan age) => (SiteHygieneFixtures.CaptureLocal - age).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    private static string Old => Ago(TimeSpan.FromDays(200));

    private static string[] Package(string id, string name, string date) => [id, name, "0", date];

    private static string[] Program(string package, string name, string dependent = "", string flags = "0", string action = "0") => [package, name, flags, dependent, action];

    private static HygieneSiteRead Site(string[][] packages, string[][] programs) =>
        SiteHygieneParity.EmptySite().Put("Packages", PackageColumns, packages).Put("Programs", ProgramColumns, programs);

    private static (IReadOnlyList<HygieneFinding> Findings, IReadOnlyList<HygieneCheckStatus> Checks) Run(HygieneSiteRead read, HygieneThresholds? thresholds = null, string area = "Packages")
    {
        var picked = SiteHygieneService.ResolveAreas(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { area });
        return HygieneEngine.Run(new HygieneContext(read, thresholds ?? new HygieneThresholds(), SiteHygieneFixtures.CaptureLocal, "MCM"), picked, probeOn: false);
    }

    private static IEnumerable<HygieneFinding> Of(IReadOnlyList<HygieneFinding> findings, string checkId) => findings.Where(f => f.CheckId == checkId);

    // ---- The catalog and the threshold ----

    [Fact]
    public void TheCatalogHolds65ChecksWithTheThreeNewOnesAndTheirSeverities()
    {
        Assert.Equal(65, HygieneCatalog.Checks.Count);
        Assert.Equal(65, HygieneCatalog.Checks.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(("Packages", HygieneSeverity.Warning), (HygieneChecks.Catalog("PKG-02").Category, HygieneChecks.Catalog("PKG-02").Severity));
        Assert.Equal(("Packages", HygieneSeverity.Error), (HygieneChecks.Catalog("PKG-03").Category, HygieneChecks.Catalog("PKG-03").Severity));
        Assert.Equal(("Task Sequences", HygieneSeverity.Warning), (HygieneChecks.Catalog("TSQ-07").Category, HygieneChecks.Catalog("TSQ-07").Severity));
        var (_, checks) = Run(SiteHygieneParity.EmptySite());
        Assert.Equal(HygieneCheckStates.Ran, checks.Single(c => c.CheckId == "PKG-02").State);
        Assert.Equal(HygieneCheckStates.Ran, checks.Single(c => c.CheckId == "PKG-03").State);
        Assert.Equal(HygieneCheckStates.NotSelected, checks.Single(c => c.CheckId == "TSQ-07").State);
    }

    [Fact]
    public void TheGraceWindowIs30DaysByDefaultForPackagesAndTaskSequences()
    {
        Assert.Equal(30, new HygieneThresholds().PackageUnusedMinAgeDays);
        Assert.Equal(30, new HygieneScanOptions(new HashSet<string>(), TimeSpan.Zero, false).Thresholds.PackageUnusedMinAgeDays);
    }

    [Fact]
    public void AnotherThresholdMovesTheGraceWindowOfBothChecks()
    {
        var date = Ago(TimeSpan.FromDays(40));
        var packages = Site([Package("MCM00101", "Old tool", date)], [Program("MCM00101", "Install")]);
        Assert.Single(Of(Run(packages).Findings, "PKG-02"));
        Assert.Empty(Of(Run(packages, new HygieneThresholds { PackageUnusedMinAgeDays = 60 }).Findings, "PKG-02"));

        var sequences = SiteHygieneParity.EmptySite().Put("TaskSequences", SequenceColumns, ["MCM00201", "Old build", "", "0", date]);
        Assert.Single(Of(Run(sequences, area: "TaskSequences").Findings, "TSQ-07"));
        Assert.Empty(Of(Run(sequences, new HygieneThresholds { PackageUnusedMinAgeDays = 60 }, "TaskSequences").Findings, "TSQ-07"));
    }

    [Fact]
    public void TheCm01CaptureHoldsNoChangeDateAndNoRunFirstSettingSoTheNewChecksRunAndFindNothingThereAsTheSourceDoes()
    {
        // The capture and the source findings are from 2026-10-24, before the checks existed: the rows have no SourceDate, DependentProgram or ActionInProgress column.
        var (findings, checks) = SiteHygieneParity.Native(SiteHygieneService.ResolveAreas(new HashSet<string>()).ToArray());
        foreach (var id in new[] { "PKG-02", "PKG-03", "TSQ-07" })
        {
            Assert.Equal(HygieneCheckStates.Ran, checks.Single(c => c.CheckId == id).State);
            Assert.DoesNotContain(findings, f => f.CheckId == id);
            Assert.DoesNotContain(SiteHygieneFixtures.SourceFindings(), f => f.CheckId == id);
        }
    }

    // ---- PKG-02 ----

    [Fact]
    public void APackageWithProgramsThatNothingUsesIsReportedWithTheDeleteFix()
    {
        var read = Site([Package("MCM00101", "Old tool", Old)], [Program("MCM00101", "Install"), Program("MCM00101", "Uninstall")]);
        var finding = Assert.Single(Of(Run(read).Findings, "PKG-02"));
        Assert.Equal(HygieneSeverity.Warning, finding.Severity);
        Assert.Equal("Package", finding.ObjectType);
        Assert.Equal("MCM00101", finding.ObjectKey);
        Assert.Equal("Old tool", finding.ObjectName);
        Assert.Equal(HygieneFixKind.RemovePackage, finding.FixKind);
        Assert.Equal("Remove-CMPackage -Id 'MCM00101' -Force", finding.FixText);
        Assert.Equal("30", finding.FixParameters[HygieneFixParameters.Days]);
        Assert.Contains("2 programs (Install, Uninstall)", finding.Evidence);
        Assert.Contains("30-day grace window", finding.Evidence);
        // A package with programs is not a PKG-01 case.
        Assert.Empty(Of(Run(read).Findings, "PKG-01"));
    }

    [Fact]
    public void ThePackageIdIsQuotedInTheDeleteFixWhateverItHolds()
    {
        var read = Site([Package("A'B[1]", "Odd 'tool' [x]", Old)], [Program("A'B[1]", "Run")]);
        var finding = Assert.Single(Of(Run(read).Findings, "PKG-02"));
        Assert.Equal("Remove-CMPackage -Id 'A''B[1]' -Force", finding.FixText);
        Assert.Equal("Odd 'tool' [x]", finding.ObjectName);
    }

    [Fact]
    public void ThePackageGraceWindowEndsAtExactly30Days()
    {
        string[][] Programs() => [Program("MCM00101", "Install")];
        Assert.Empty(Of(Run(Site([Package("MCM00101", "New", Ago(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1)))], Programs())).Findings, "PKG-02"));
        Assert.Single(Of(Run(Site([Package("MCM00101", "Edge", Ago(TimeSpan.FromDays(30)))], Programs())).Findings, "PKG-02"));
        Assert.Empty(Of(Run(Site([Package("MCM00101", "Future", Ago(TimeSpan.FromDays(-1)))], Programs())).Findings, "PKG-02"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a date")]
    [InlineData("2026-09-01")]
    public void APackageWithNoUsableChangeDateIsNotReported(string date)
    {
        var read = Site([Package("MCM00101", "Undated", date)], [Program("MCM00101", "Install")]);
        Assert.Empty(Of(Run(read).Findings, "PKG-02"));
    }

    [Fact]
    public void ADeploymentKeepsThePackage()
    {
        var read = Site([Package("MCM00101", "Deployed", Old)], [Program("MCM00101", "Install")]).Put("Deployments", ["DeploymentID", "PackageID"], ["{1}", "MCM00101"]);
        Assert.Empty(Of(Run(read).Findings, "PKG-02"));
    }

    [Fact]
    public void ATaskSequenceReferenceRowKeepsThePackageAlsoWhenTheTaskSequenceIsNotInTheList()
    {
        // MCM00999 is no task sequence of the list: a task sequence outside the scope of the account, or a deleted one. Its reference rows still count.
        var read = Site([Package("MCM00101", "Used by a row", Old), Package("MCM00102", "Used by a step", Old), Package("MCM00103", "Free", Old)],
                [Program("MCM00101", "Install"), Program("MCM00102", "Install"), Program("MCM00103", "Install")])
            .Put("TaskSequences", SequenceColumns, ["MCM00008", "Build", "", "0", Old])
            .Put("TsReferences", ReferenceColumns, ["MCM00999", "MCM00101"])
            .Put("TsSteps", StepColumns, ["MCM00008", "MCM00102", "0"]);
        Assert.Equal(["MCM00103"], Of(Run(read).Findings, "PKG-02").Select(f => f.ObjectKey));
    }

    [Fact]
    public void AProgramOfAnotherPackageThatRunsAProgramFirstKeepsThePackageButOneOfItsOwnPackageDoesNot()
    {
        var read = Site(
            [Package("MCM00101", "Prerequisite", Old), Package("MCM00102", "Main", Old), Package("MCM00103", "Same package", Old), Package("MCM00104", "Lower case", Old)],
            [
                Program("MCM00101", "Install"),
                Program("MCM00102", "Install", "MCM00101;;Install"),
                Program("MCM00103", "Install"),
                Program("MCM00103", "Second", ";;Install"),
                Program("MCM00103", "Third", "MCM00103;;Install"),
                Program("MCM00104", "Install"),
                Program("MCM00102", "Other", "mcm00104;;Install")
            ]);
        // MCM00101 and MCM00104 are run first by a program of MCM00102. MCM00102 itself and MCM00103 are used by nothing but their own programs.
        Assert.Equal(["MCM00102", "MCM00103"], Of(Run(read).Findings, "PKG-02").Select(f => f.ObjectKey).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheClientPackageAndAPackageThatIsNoStandardPackageAreSkipped()
    {
        var read = Site([Package("MCM00004", "Configuration Manager Client Package", Old), ["MCM00005", "Image", "257", Old]], [Program("MCM00004", "Install"), Program("MCM00005", "Install")]);
        Assert.Empty(Of(Run(read).Findings, "PKG-02"));
    }

    [Fact]
    public void APackageWithoutProgramsIsLeftToPkg01()
    {
        var read = Site([Package("MCM00101", "Empty", Old)], []);
        Assert.Empty(Of(Run(read).Findings, "PKG-02"));
        Assert.Single(Of(Run(read).Findings, "PKG-01"));
    }

    [Fact]
    public void PackageChecksDoNotRunOverAFailedProgramRead()
    {
        var read = Site([Package("MCM00101", "Old tool", Old)], [Program("MCM00101", "Install")]);
        read.Tables["Programs"].State = HygieneSetStates.Failed;
        var (findings, checks) = Run(read);
        Assert.Empty(findings);
        Assert.Equal(HygieneCheckStates.NotRun, checks.Single(c => c.CheckId == "PKG-02").State);
        Assert.Equal(HygieneCheckStates.NotRun, checks.Single(c => c.CheckId == "PKG-03").State);
    }

    // ---- PKG-03 ----

    private static HygieneFinding Chain(HygieneSiteRead read, string key) => Assert.Single(Of(Run(read).Findings, "PKG-03"), f => f.ObjectKey == key);

    [Fact]
    public void ALoopIsReportedForEachProgramOfTheLoop()
    {
        var read = Site([Package("MCM00101", "A", Old), Package("MCM00102", "B", Old)],
            [Program("MCM00101", "One", "MCM00102;;Two"), Program("MCM00102", "Two", "MCM00101;;One")]);
        var findings = Of(Run(read).Findings, "PKG-03").OrderBy(f => f.ObjectKey, StringComparer.Ordinal).ToList();
        Assert.Equal(["MCM00101|One", "MCM00102|Two"], findings.Select(f => f.ObjectKey));
        Assert.All(findings, f => Assert.Equal(HygieneSeverity.Error, f.Severity));
        Assert.Contains("a loop", findings[0].Evidence);
        Assert.Contains("Chain: 'One' (MCM00101) -> 'Two' (MCM00102) -> 'One' (MCM00101)", findings[0].Evidence);
    }

    [Fact]
    public void AProgramThatRunsItselfFirstIsALoop()
    {
        var read = Site([Package("MCM00101", "A", Old)], [Program("MCM00101", "One", ";;One")]);
        Assert.Contains("a loop", Chain(read, "MCM00101|One").Evidence);
    }

    [Fact]
    public void AMissingPackageIsReported()
    {
        var read = Site([Package("MCM00101", "A", Old)], [Program("MCM00101", "One", "MCM00999;;Two")]);
        var finding = Chain(read, "MCM00101|One");
        Assert.Contains("package MCM00999 does not exist, or the account cannot read it", finding.Evidence);
        Assert.Equal("A / One", finding.ObjectName);
    }

    [Theory]
    [InlineData("MCM00102;;Missing")]
    [InlineData(";;Missing")]
    public void AMissingProgramOfAnExistingPackageIsReported(string dependent)
    {
        var package = dependent.StartsWith(';') ? "MCM00101" : "MCM00102";
        var read = Site([Package("MCM00101", "A", Old), Package("MCM00102", "B", Old)], [Program("MCM00101", "One", dependent), Program("MCM00102", "Other")]);
        Assert.Contains($"package {package} has no program 'Missing'", Chain(read, "MCM00101|One").Evidence);
    }

    [Fact]
    public void ADisabledTargetProgramIsReportedAndAnEnabledOneIsNot()
    {
        var read = Site([Package("MCM00101", "A", Old), Package("MCM00102", "B", Old)],
            [Program("MCM00101", "One", "MCM00102;;Off"), Program("MCM00101", "Two", "MCM00102;;On"), Program("MCM00102", "Off", flags: "4096"), Program("MCM00102", "On", flags: "8192")]);
        var findings = Of(Run(read).Findings, "PKG-03").ToList();
        var finding = Assert.Single(findings);
        Assert.Equal("MCM00101|One", finding.ObjectKey);
        Assert.Contains("program 'Off' of package MCM00102 is disabled", finding.Evidence);
    }

    [Fact]
    public void ATargetThatTheSiteDeletesIsReportedAndSoIsNotAProgramThatTheSiteDeletes()
    {
        var read = Site([Package("MCM00101", "A", Old), Package("MCM00102", "B", Old)],
            [Program("MCM00101", "One", "MCM00102;;Gone"), Program("MCM00102", "Gone", action: "3"), Program("MCM00102", "Own", "MCM00999;;Nothing", action: "3")]);
        var findings = Of(Run(read).Findings, "PKG-03").ToList();
        var finding = Assert.Single(findings);
        Assert.Equal("MCM00101|One", finding.ObjectKey);
        Assert.Contains("the site deletes program 'Gone' of package MCM00102", finding.Evidence);
    }

    [Fact]
    public void AChainThatBreaksFurtherDownIsReportedForEveryProgramThatStartsIt()
    {
        var read = Site([Package("MCM00101", "A", Old)],
            [Program("MCM00101", "One", ";;Two"), Program("MCM00101", "Two", ";;Three"), Program("MCM00101", "Three", ";;Four"), Program("MCM00101", "Four", flags: "4096")]);
        Assert.Equal(["MCM00101|One", "MCM00101|Three", "MCM00101|Two"], Of(Run(read).Findings, "PKG-03").Select(f => f.ObjectKey).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AHealthyChainAndAProgramWithoutOneAreNotReportedAndMatchingIgnoresCase()
    {
        var read = Site([Package("MCM00101", "A", Old), Package("MCM00102", "B", Old)],
            [Program("MCM00101", "One", "mcm00102;;RUN"), Program("MCM00102", "Run"), Program("MCM00102", "Plain", "  ")]);
        Assert.Empty(Of(Run(read).Findings, "PKG-03"));
    }

    [Fact]
    public void ThePkg03FindingHasNoFixAndNamesTheProgramInTheConsoleGuidanceWithQuotesAndBracketsIntact()
    {
        var read = Site([Package("MCM00101", "Tool 'x' [64]", Old)], [Program("MCM00101", "It's [on]", ";;Missing")]);
        var finding = Chain(read, "MCM00101|It's [on]");
        Assert.Equal(HygieneFixKind.None, finding.FixKind);
        Assert.Null(finding.FixText);
        Assert.Equal("Tool 'x' [64] / It's [on]", finding.ObjectName);
        Assert.Contains("'Tool 'x' [64]' > Programs > 'It's [on]'", finding.Guidance);
        Assert.Contains("Run another program first", finding.Guidance);
    }

    // ---- TSQ-07 ----

    private static HygieneSiteRead Sequences(params string[][] sequences) => SiteHygieneParity.EmptySite().Put("TaskSequences", SequenceColumns, sequences);

    private static IEnumerable<HygieneFinding> Unused(HygieneSiteRead read) => Of(Run(read, area: "TaskSequences").Findings, "TSQ-07");

    [Fact]
    public void ATaskSequenceThatNothingUsesIsReportedWithTheDeleteFix()
    {
        var finding = Assert.Single(Unused(Sequences(["MCM00201", "Old build", "", "0", Old])));
        Assert.Equal(HygieneSeverity.Warning, finding.Severity);
        Assert.Equal("TaskSequence", finding.ObjectType);
        Assert.Equal("MCM00201", finding.ObjectKey);
        Assert.Equal("Old build", finding.ObjectName);
        Assert.Equal(HygieneFixKind.RemoveTaskSequence, finding.FixKind);
        Assert.Equal("Remove-CMTaskSequence -TaskSequencePackageId 'MCM00201' -Force", finding.FixText);
        Assert.Equal("30", finding.FixParameters[HygieneFixParameters.Days]);
        Assert.Contains("30-day grace window", finding.Evidence);
        Assert.Contains("stand-alone media or prestaged media", finding.Recommendation);
    }

    [Fact]
    public void TheTaskSequenceIdIsQuotedInTheDeleteFixWhateverItHolds()
    {
        var finding = Assert.Single(Unused(Sequences(["A'B[1]", "Odd 'build' [x]", "", "0", Old])));
        Assert.Equal("Remove-CMTaskSequence -TaskSequencePackageId 'A''B[1]' -Force", finding.FixText);
        Assert.Equal("Odd 'build' [x]", finding.ObjectName);
    }

    [Fact]
    public void TheTaskSequenceGraceWindowEndsAtExactly30DaysAndAnUndatedOneIsSkipped()
    {
        Assert.Empty(Unused(Sequences(["MCM00201", "New", "", "0", Ago(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1))])));
        Assert.Single(Unused(Sequences(["MCM00201", "Edge", "", "0", Ago(TimeSpan.FromDays(30))])));
        Assert.Empty(Unused(Sequences(["MCM00201", "Undated", "", "0", ""])));
        Assert.Empty(Unused(Sequences(["MCM00201", "Not a date", "", "0", "2026-01-01"])));
    }

    [Fact]
    public void ADeploymentKeepsTheTaskSequence()
    {
        var read = Sequences(["MCM00201", "Deployed", "", "0", Old]).Put("Deployments", ["DeploymentID", "PackageID"], ["{1}", "MCM00201"]);
        Assert.Empty(Unused(read));
    }

    [Fact]
    public void ARunTaskSequenceStepOfAnotherTaskSequenceKeepsItAlsoWhenThatTaskSequenceIsNotInTheList()
    {
        var read = Sequences(["MCM00201", "Child by row", "", "0", Old], ["MCM00202", "Child by step", "", "0", Old], ["MCM00203", "Child of a stale row", "", "0", Old],
                ["MCM00204", "Free", "", "0", Old], ["MCM00205", "Parent", "", "0", Old])
            .Put("TsReferences", ReferenceColumns, ["MCM00205", "MCM00201"], ["MCM00999", "MCM00203"])
            .Put("TsSteps", StepColumns, ["MCM00205", "MCM00202", "0"]);
        // The parent MCM00205 is itself unused. MCM00999 is no task sequence of the list: its rows still count.
        Assert.Equal(["MCM00204", "MCM00205"], Unused(read).Select(f => f.ObjectKey).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ATaskSequenceThatNamesItselfDoesNotKeepItself()
    {
        var read = Sequences(["MCM00201", "Self", "", "0", Old]).Put("TsReferences", ReferenceColumns, ["MCM00201", "MCM00201"], ["MCM00201", "MCM00050"]);
        Assert.Single(Unused(read));
    }

    [Fact]
    public void TheTaskSequenceCheckDoesNotRunOverAFailedDeploymentRead()
    {
        var read = Sequences(["MCM00201", "Old build", "", "0", Old]);
        read.Tables["Deployments"].State = HygieneSetStates.Failed;
        var (findings, checks) = Run(read, area: "TaskSequences");
        Assert.Empty(Of(findings, "TSQ-07"));
        var check = checks.Single(c => c.CheckId == "TSQ-07");
        Assert.Equal(HygieneCheckStates.NotRun, check.State);
        Assert.Contains("deployments failed", check.Reason);
    }

    // ---- The fixes through the real script and the stub site ----

    private static JsonObject State(Action<JsonObject> change)
    {
        var state = SiteHygieneFixtures.StubState();
        change(state);
        return state;
    }

    private static JsonArray Class(JsonObject state, string name)
    {
        var classes = state["Classes"]!.AsObject();
        return classes[name] as JsonArray ?? (JsonArray)(classes[name] = new JsonArray());
    }

    private static void AddUnusedPackage(JsonObject state, string id = "MCM00301", string date = "2026-04-01T00:00:00")
    {
        Class(state, "SMS_Package").Add(new JsonObject { ["PackageID"] = id, ["Name"] = "ZZ Old tool", ["PackageType"] = "0", ["SourceDate"] = date });
        Class(state, "SMS_Program").Add(new JsonObject { ["PackageID"] = id, ["ProgramName"] = "Install", ["ProgramFlags"] = "0", ["DependentProgram"] = "", ["ActionInProgress"] = "0" });
    }

    private static void AddUnusedSequence(JsonObject state, string id = "MCM00302", string date = "2026-04-01T00:00:00") =>
        Class(state, "SMS_TaskSequencePackage").Add(new JsonObject { ["PackageID"] = id, ["Name"] = "ZZ Old build", ["BootImageID"] = "", ["ProgramFlags"] = "0", ["SourceDate"] = date });

    [Fact]
    public async Task APackageWithProgramsIsFoundByTheScriptAndDeletedAndReadBack()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var result = await h.ScanAsync("Packages");
        var finding = Assert.Single(result.Findings, f => f.CheckId == "PKG-02");
        Assert.Equal("MCM00301", finding.ObjectKey);
        Assert.DoesNotContain(result.Findings, f => f.CheckId == "PKG-03");

        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.False(change.Blocked, string.Join(" ", change.Checks.Select(c => c.Message)));
        Assert.Contains(change.Impact, l => l.StartsWith("A package of check PKG-02 has programs.", StringComparison.Ordinal));
        var outcome = await ApplyAsync(h, change);
        Assert.Equal(HygieneResults.Done, Assert.Single(outcome.Objects).Result);
        Assert.Equal("Remove-CMPackage -Id 'MCM00301' -Force", Assert.Single(h.Site.Commands));
        RanExactlyThePlan(h, change);
    }

    [Fact]
    public async Task APackageThatAProgramOfAnotherPackageRunsFirstIsNotDeletedAfterTheScan()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        Class(h.Site.State, "SMS_Program").Add(new JsonObject { ["PackageID"] = "MCM00001", ["ProgramName"] = "Later", ["ProgramFlags"] = "0", ["DependentProgram"] = "MCM00301;;Install", ["ActionInProgress"] = "0" });
        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.True(change.Blocked);
        Assert.Equal("Skipped: the finding no longer holds: 1 program of other packages runs a program of the package first now.", Assert.Single(change.Dropped).Message);
        Assert.Empty(h.Site.Commands);
    }

    [Fact]
    public async Task APackageThatChangedInsideTheGraceWindowAfterTheScanIsNotDeleted()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        Class(h.Site.State, "SMS_Package").OfType<JsonObject>().Single(p => (string?)p["PackageID"] == "MCM00301")["SourceDate"] = "2026-10-20T00:00:00";
        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.True(change.Blocked);
        Assert.Equal("Skipped: the finding no longer holds: the content of the package changed less than 30 days ago.", Assert.Single(change.Dropped).Message);
    }

    [Fact]
    public async Task ADeploymentOrATaskSequenceThatAppearsAfterTheScanStopsThePkg02Delete()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        Class(h.Site.State, "SMS_DeploymentSummary").Add(new JsonObject { ["DeploymentID"] = "{ABC}", ["PackageID"] = "MCM00301", ["FeatureType"] = "2" });
        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.Equal("Skipped: the finding no longer holds: the package has 1 deployment now.", Assert.Single(change.Dropped).Message);
        Assert.Empty(h.Site.Commands);

        using var referenced = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var again = Assert.Single((await referenced.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        Class(referenced.Site.State, "SMS_TaskSequencePackageReference_All").Add(new JsonObject { ["PackageID"] = "MCM00008", ["ObjectID"] = "MCM00301" });
        var second = await PrepareAsync(referenced, HygieneFixKind.RemovePackage, again);
        Assert.Equal("Skipped: the finding no longer holds: 1 task sequence uses the package now.", Assert.Single(second.Dropped).Message);
        Assert.Empty(referenced.Site.Commands);
    }

    private static readonly System.Text.Json.Nodes.JsonObject[] LimitedUsers =
    [
        new() { ["LogonName"] = "$me", ["Permissions"] = new JsonArray(new JsonObject { ["CategoryID"] = "SCOPE1", ["CategoryName"] = "Sales", ["CategoryTypeID"] = 29, ["RoleID"] = "SMS0004R", ["RoleName"] = "Asset Manager" }) }
    ];

    private static void Limit(JsonObject state) => state["Options"]!["ScopeUsers"] = new JsonArray(LimitedUsers.Select(u => (JsonNode)u.DeepClone()).ToArray());

    [Fact]
    public async Task AnAccountWithALimitedScopeDoesNotDeleteAPkg02PackageAtThePlanOrAtTheWrite()
    {
        using var planned = new SiteHygieneHarness(State(s => { AddUnusedPackage(s); Limit(s); }));
        var finding = Assert.Single((await planned.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var change = await PrepareAsync(planned, HygieneFixKind.RemovePackage, finding);
        Assert.Equal("Skipped: the finding no longer holds: the account does not read every package, so the delete is refused.", Assert.Single(change.Dropped).Message);
        Assert.Empty(planned.Site.Commands);

        // The scope changes after the plan: the write refuses in the same command.
        using var written = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var clean = Assert.Single((await written.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var plan = await PrepareAsync(written, HygieneFixKind.RemovePackage, clean);
        Assert.False(plan.Blocked);
        written.Site.BeforeRun = (p, site) => { if ((string?)p["Operation"] == "Apply") Limit(site.State); };
        var outcome = await ApplyAsync(written, plan);
        var result = Assert.Single(outcome.Objects);
        Assert.Equal(HygieneResults.Skipped, result.Result);
        Assert.Equal("Skipped: the account does not read every package, so the delete is refused. Nothing was changed.", result.Message);
        Assert.Empty(written.Site.Commands);
    }

    private static void AllScopeWithRole(JsonObject state, string roleId, string roleName) => state["Options"]!["ScopeUsers"] = new JsonArray(new JsonObject
    {
        ["LogonName"] = "$me",
        ["Permissions"] = new JsonArray(new JsonObject { ["CategoryID"] = "SMS00ALL", ["CategoryName"] = "All", ["CategoryTypeID"] = 29, ["RoleID"] = roleId, ["RoleName"] = roleName })
    });

    [Fact]
    public async Task AnAccountWithTheAllScopeAndARoleThatReadsPackagesDeletesAPkg02PackageButNotATaskSequence()
    {
        // The role SMS0012R reads the package object type only: the same account must not delete a task sequence.
        using var package = new SiteHygieneHarness(State(s => { AddUnusedPackage(s); AllScopeWithRole(s, "SMS0012R", "Package Manager"); }));
        var finding = Assert.Single((await package.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var plan = await PrepareAsync(package, HygieneFixKind.RemovePackage, finding);
        Assert.False(plan.Blocked);
        Assert.Equal(HygieneResults.Done, Assert.Single((await ApplyAsync(package, plan)).Objects).Result);

        using var sequence = new SiteHygieneHarness(State(s => { AddUnusedSequence(s); AllScopeWithRole(s, "SMS0012R", "Package Manager"); }));
        var tsFinding = Assert.Single((await sequence.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var change = await PrepareAsync(sequence, HygieneFixKind.RemoveTaskSequence, tsFinding);
        Assert.Equal("Skipped: the finding no longer holds: the account does not read every task sequence, so the delete is refused.", Assert.Single(change.Dropped).Message);
        Assert.Empty(sequence.Site.Commands);
    }

    [Fact]
    public async Task AnAccountThatReadsApplicationsOnlyDoesNotDeleteAPkg02Package()
    {
        using var h = new SiteHygieneHarness(State(s => { AddUnusedPackage(s); AllScopeWithRole(s, "SMS0002R", "Application Reader"); }));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.Equal("Skipped: the finding no longer holds: the account does not read every package, so the delete is refused.", Assert.Single(change.Dropped).Message);
        Assert.Empty(h.Site.Commands);
    }

    [Fact]
    public async Task AnAccountWithTheAllScopeAndATaskSequenceRoleDeletesATsq07TaskSequence()
    {
        using var h = new SiteHygieneHarness(State(s => { AddUnusedSequence(s); AllScopeWithRole(s, "SMS0013R", "Task Sequence Manager"); }));
        var finding = Assert.Single((await h.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var plan = await PrepareAsync(h, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.False(plan.Blocked);
        Assert.Equal(HygieneResults.Done, Assert.Single((await ApplyAsync(h, plan)).Objects).Result);
        Assert.Equal("Remove-CMTaskSequence -TaskSequencePackageId 'MCM00302' -Force", Assert.Single(h.Site.Commands));
    }

    [Fact]
    public async Task AnAccountWithALimitedScopeDoesNotDeleteATsq07TaskSequenceAtThePlanOrAtTheWrite()
    {
        using var planned = new SiteHygieneHarness(State(s => { AddUnusedSequence(s); Limit(s); }));
        var finding = Assert.Single((await planned.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var change = await PrepareAsync(planned, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.Equal("Skipped: the finding no longer holds: the account does not read every task sequence, so the delete is refused.", Assert.Single(change.Dropped).Message);
        Assert.Empty(planned.Site.Commands);

        // The scope changes after the plan: the write refuses in the same command.
        using var written = new SiteHygieneHarness(State(s => AddUnusedSequence(s)));
        var clean = Assert.Single((await written.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var plan = await PrepareAsync(written, HygieneFixKind.RemoveTaskSequence, clean);
        Assert.False(plan.Blocked);
        written.Site.BeforeRun = (p, site) => { if ((string?)p["Operation"] == "Apply") Limit(site.State); };
        var result = Assert.Single((await ApplyAsync(written, plan)).Objects);
        Assert.Equal(HygieneResults.Skipped, result.Result);
        Assert.Equal("Skipped: the account does not read every task sequence, so the delete is refused. Nothing was changed.", result.Message);
        Assert.Empty(written.Site.Commands);
    }

    [Fact]
    public async Task AnObjectTypeThatTheSiteDoesNotNameRefusesBothDeletes()
    {
        using var h = new SiteHygieneHarness(State(s => { AddUnusedPackage(s); Class(s, "SMS_RbacSecuredObject").Add(new JsonObject { ["ObjectTypeID"] = 31, ["ObjectTypeName"] = "SMS_Application" }); }));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var change = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.Equal("Skipped: the finding no longer holds: the account does not read every package, so the delete is refused.", Assert.Single(change.Dropped).Message);
        Assert.Empty(h.Site.Commands);
    }

    [Fact]
    public async Task AProgramOfAnotherPackageThatRunsAProgramFirstAfterThePlanStopsTheDeleteInTheSameCommand()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedPackage(s)));
        var finding = Assert.Single((await h.ScanAsync("Packages")).Findings, f => f.CheckId == "PKG-02");
        var plan = await PrepareAsync(h, HygieneFixKind.RemovePackage, finding);
        Assert.False(plan.Blocked);
        h.Site.BeforeRun = (p, site) =>
        {
            if ((string?)p["Operation"] == "Apply")
                site.Class("SMS_Program").Add(new JsonObject { ["PackageID"] = "MCM00001", ["ProgramName"] = "Later", ["ProgramFlags"] = "0", ["DependentProgram"] = "MCM00301;;Install", ["ActionInProgress"] = "0" });
        };
        var result = Assert.Single((await ApplyAsync(h, plan)).Objects);
        Assert.Equal(HygieneResults.Skipped, result.Result);
        Assert.Contains("a program of another package runs one of its programs first", result.Message);
        Assert.Empty(h.Site.Commands);
    }

    [Theory]
    [InlineData("reference", "a task sequence references it")]
    [InlineData("step", "a task sequence references it")]
    [InlineData("deployment", "a deployment targets it or uses it")]
    public async Task ATaskSequenceThatIsUsedAfterThePlanIsNotDeletedByTheCommand(string use, string text)
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedSequence(s)));
        var finding = Assert.Single((await h.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var plan = await PrepareAsync(h, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.False(plan.Blocked);
        h.Site.BeforeRun = (p, site) =>
        {
            if ((string?)p["Operation"] != "Apply") return;
            switch (use)
            {
                case "reference": site.Class("SMS_TaskSequencePackageReference_All").Add(new JsonObject { ["PackageID"] = "MCM00008", ["ObjectID"] = "MCM00302" }); break;
                case "step": site.Class("SMS_TaskSequencePackage").OfType<JsonObject>().Single(t => (string?)t["PackageID"] == "MCM00008")["References"] = new JsonArray(new JsonObject { ["Package"] = "MCM00302", ["Type"] = 0 }); break;
                default: site.Class("SMS_DeploymentSummary").Add(new JsonObject { ["DeploymentID"] = "{DEF}", ["PackageID"] = "MCM00302", ["FeatureType"] = "7" }); break;
            }
        };
        var result = Assert.Single((await ApplyAsync(h, plan)).Objects);
        Assert.Equal(HygieneResults.Skipped, result.Result);
        Assert.Contains(text, result.Message);
        Assert.Empty(h.Site.Commands);
    }

    [Fact]
    public async Task AStepOfTheTaskSequenceThatNamesItselfIsNotAUseInTheScanTheGateOrTheCommand()
    {
        using var h = new SiteHygieneHarness(State(s =>
        {
            AddUnusedSequence(s);
            Class(s, "SMS_TaskSequencePackage").OfType<JsonObject>().Single(t => (string?)t["PackageID"] == "MCM00302")["References"] = new JsonArray(new JsonObject { ["Package"] = "MCM00302", ["Type"] = 0 });
        }));
        var finding = Assert.Single((await h.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        var plan = await PrepareAsync(h, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.False(plan.Blocked);
        Assert.Equal(HygieneResults.Done, Assert.Single((await ApplyAsync(h, plan)).Objects).Result);
        Assert.Equal("Remove-CMTaskSequence -TaskSequencePackageId 'MCM00302' -Force", Assert.Single(h.Site.Commands));
    }

    [Fact]
    public async Task ATaskSequenceThatNothingUsesIsFoundByTheScriptAndDeletedAndReadBack()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedSequence(s)));
        var result = await h.ScanAsync("TaskSequences");
        var finding = Assert.Single(result.Findings, f => f.CheckId == "TSQ-07");
        Assert.Equal("MCM00302", finding.ObjectKey);

        var change = await PrepareAsync(h, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.False(change.Blocked, string.Join(" ", change.Checks.Select(c => c.Message)));
        Assert.Contains(change.Impact, l => l.StartsWith("Stand-alone media and prestaged media", StringComparison.Ordinal));
        var outcome = await ApplyAsync(h, change);
        Assert.Equal(HygieneResults.Done, Assert.Single(outcome.Objects).Result);
        Assert.Equal("Remove-CMTaskSequence -TaskSequencePackageId 'MCM00302' -Force", Assert.Single(h.Site.Commands));
        RanExactlyThePlan(h, change);
    }

    [Fact]
    public async Task ATaskSequenceThatAnotherOneRunsOrThatIsDeployedAfterTheScanIsNotDeleted()
    {
        using var h = new SiteHygieneHarness(State(s => AddUnusedSequence(s)));
        var finding = Assert.Single((await h.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        Class(h.Site.State, "SMS_TaskSequencePackageReference_All").Add(new JsonObject { ["PackageID"] = "MCM00008", ["ObjectID"] = "MCM00302" });
        var change = await PrepareAsync(h, HygieneFixKind.RemoveTaskSequence, finding);
        Assert.Equal("Skipped: the finding no longer holds: 1 other task sequence runs the task sequence now.", Assert.Single(change.Dropped).Message);

        using var deployed = new SiteHygieneHarness(State(s => AddUnusedSequence(s)));
        var again = Assert.Single((await deployed.ScanAsync("TaskSequences")).Findings, f => f.CheckId == "TSQ-07");
        Class(deployed.Site.State, "SMS_DeploymentSummary").Add(new JsonObject { ["DeploymentID"] = "{DEF}", ["PackageID"] = "MCM00302", ["FeatureType"] = "7" });
        var second = await PrepareAsync(deployed, HygieneFixKind.RemoveTaskSequence, again);
        Assert.Equal("Skipped: the finding no longer holds: the task sequence has 1 deployment now.", Assert.Single(second.Dropped).Message);
        Assert.Empty(h.Site.Commands);
        Assert.Empty(deployed.Site.Commands);
    }

    [Fact]
    public void ThePackageFixKindIsRefusedForAFindingOfAnotherCheckAndTheNewKindForAnyButTsq07()
    {
        var pkg03 = HygieneChecks.F("PKG-03", "Program", "MCM00101|One", "A / One", "e", "r", HygieneFixKind.RemovePackage, HygieneChecks.Params((HygieneFixParameters.Id, "MCM00101")));
        Assert.NotNull(HygieneFixRules.Gate(HygieneFixKind.RemovePackage, pkg03));
        var other = HygieneChecks.F("TSQ-02", "BootImage", "MCM00110", "Boot", "e", "r", HygieneFixKind.RemoveTaskSequence, HygieneChecks.Params((HygieneFixParameters.Id, "MCM00110")));
        Assert.NotNull(HygieneFixRules.Gate(HygieneFixKind.RemoveTaskSequence, other));
        Assert.True(HygieneFixKinds.IsDelete(HygieneFixKind.RemoveTaskSequence));
        Assert.Contains(HygieneFixKind.RemoveTaskSequence, SiteHygieneService.SupportedKinds);
    }
}
