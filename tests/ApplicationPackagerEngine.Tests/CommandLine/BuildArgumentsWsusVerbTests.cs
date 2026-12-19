using ApplicationPackagerBuild;

namespace ApplicationPackagerEngine.Tests.CommandLine;

/// <summary>The --wsus verbs of the command line: what parses and what is refused.</summary>
public sealed class BuildArgumentsWsusVerbTests
{
    private const string Id = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string Other = "bbbbbbbb-0000-0000-0000-000000000003";

    private static BuildOptions Parsed(params string[] args)
    {
        var parsed = BuildArguments.Parse(args);
        Assert.True(parsed.Ok, parsed.Error);
        return parsed.Options!;
    }

    private static string Refused(params string[] args)
    {
        var parsed = BuildArguments.Parse(args);
        Assert.False(parsed.Ok);
        return parsed.Error!;
    }

    [Fact]
    public void ListNeedsNothingElseAndAcceptsACsvFileAndAllPublishers()
    {
        var plain = Parsed("--wsus", "list");
        var full = Parsed("--wsus", "list", "--csv", @"C:\temp\list.csv", "--all-publishers", "--wsus-server", "wsus01.contoso.com", "--wsus-port", "8531", "--wsus-use-ssl");

        Assert.Equal("list", plain.WsusVerb);
        Assert.False(plain.AllPublishers);
        Assert.Null(plain.CsvPath);
        Assert.Equal(@"C:\temp\list.csv", full.CsvPath);
        Assert.True(full.AllPublishers);
        Assert.Equal("wsus01.contoso.com", full.WsusServer);
        Assert.Equal(8531, full.WsusPort);
        Assert.Equal(true, full.WsusUseSsl);
    }

    [Fact]
    public void ApproveTakesSeveralIdsOnceEachAndAUtcDeadline()
    {
        var options = Parsed("--wsus", "approve", "--package-id", $"{Id},{Other};{Id}", "--deadline", "2026-12-31 18:00", "--wsus-approval-group", "Pilot");

        Assert.Equal([Guid.Parse(Id), Guid.Parse(Other)], options.PackageIds);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero), options.Deadline);
        Assert.Equal("Pilot", options.WsusApprovalGroup);
    }

    [Fact]
    public void TheVerbNameIgnoresCase() => Assert.Equal("approve-removal", Parsed("--wsus", "Approve-Removal", "--package-id", Id).WsusVerb);

    [Theory]
    [InlineData("expire")]
    [InlineData("remove")]
    public void AVerbThatCannotBeUndoneNeedsYes(string verb)
    {
        Assert.Equal($"--wsus {verb} cannot be undone: add --yes to run it.", Refused("--wsus", verb, "--package-id", Id));
        Assert.True(Parsed("--wsus", verb, "--package-id", Id, "--yes").Yes);
    }

    [Theory]
    [InlineData("expire-superseded")]
    [InlineData("clean-up")]
    public void AVerbWithoutIdsThatCannotBeUndoneNeedsYes(string verb)
    {
        Assert.Equal($"--wsus {verb} cannot be undone: add --yes to run it.", Refused("--wsus", verb));
        Assert.Equal(verb, Parsed("--wsus", verb, "--yes").WsusVerb);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("approve-removal")]
    [InlineData("decline")]
    [InlineData("expire")]
    [InlineData("remove")]
    public void AVerbOnNamedUpdatesNeedsAnId(string verb) =>
        Assert.Equal($"--wsus {verb} needs --package-id <id[,id...]>.", Refused("--wsus", verb, "--yes"));

    [Theory]
    [InlineData("list")]
    [InlineData("expire-superseded")]
    [InlineData("clean-up")]
    public void AVerbThatNamesNoUpdatesRefusesAnId(string verb) =>
        Assert.Equal($"Option '--package-id' does not apply to --wsus {verb}.", Refused("--wsus", verb, "--yes", "--package-id", Id));

    [Fact]
    public void RefusesAnUnknownVerbAndNamesTheKnownOnes() =>
        Assert.Equal("Unknown --wsus verb 'purge'; expected list, approve, approve-removal, decline, expire, expire-superseded, remove, clean-up.", Refused("--wsus", "purge"));

    [Fact]
    public void RefusesAnIdThatIsNotAGuid() =>
        Assert.Equal("Option '--package-id' takes update IDs (GUIDs) separated by commas; 'tool' is not one.", Refused("--wsus", "decline", "--package-id", "tool"));

    [Fact]
    public void RefusesADeadlineOutsideAnApprovalAndABadOrEmptyDeadline()
    {
        Assert.Equal("Option '--deadline' applies to --wsus approve and --wsus approve-removal only.", Refused("--wsus", "decline", "--package-id", Id, "--deadline", "2026-12-31"));
        Assert.StartsWith("The deadline 'later' is not a date and time.", Refused("--wsus", "approve", "--package-id", Id, "--deadline", "later"));
        Assert.StartsWith("Option '--deadline' was given an empty value", Refused("--wsus", "approve", "--package-id", Id, "--deadline", " "));
    }

    [Fact]
    public void RefusesACsvFileOutsideAList() =>
        Assert.Equal("Option '--csv' applies to --wsus list only.", Refused("--wsus", "decline", "--package-id", Id, "--csv", "x.csv"));

    [Fact]
    public void RefusesOptionsOfABuildAndOfTheCveReport()
    {
        Assert.Equal("Option '--application' does not apply to --wsus list: it belongs to a build.", Refused("--wsus", "list", "--application", "putty"));
        Assert.Equal("Option '--package' does not apply to --wsus list: it belongs to a build.", Refused("--wsus", "list", "--package"));
        Assert.Contains("does not apply to --wsus list", Refused("--wsus", "list", "--cve-report"));
    }

    [Fact]
    public void RefusesAPortOutsideTheRange() =>
        Assert.Equal("Option '--wsus-port' takes a port number from 1 to 65535.", Refused("--wsus", "list", "--wsus-port", "70000"));

    [Fact]
    public void TheVerbOptionsWithoutAVerbAreRefused()
    {
        foreach (var option in new[] { "--package-id", "--deadline", "--csv" })
            Assert.Contains(option.TrimStart('-'), Refused(option, "x"));
        Assert.Contains("all-publishers", Refused("--all-publishers"));
    }

    [Fact]
    public void TheVerbListsAreConsistent()
    {
        Assert.Equal(8, WsusVerbs.All.Count);
        Assert.Equal(["approve", "approve-removal", "decline", "expire", "remove"], WsusVerbs.All.Where(WsusVerbs.NeedsPackageIds));
        Assert.Equal(["expire", "expire-superseded", "remove", "clean-up"], WsusVerbs.All.Where(WsusVerbs.NeedsConfirmation));
        Assert.Equal(["approve", "approve-removal"], WsusVerbs.All.Where(WsusVerbs.IsApproval));
    }

    [Fact]
    public void TheUsageTextNamesTheVerbs()
    {
        var usage = BuildArguments.Usage;

        foreach (var verb in WsusVerbs.All) Assert.Contains(verb, usage);
        Assert.Contains("--package-id", usage);
        Assert.Contains("--deadline", usage);
    }
}
