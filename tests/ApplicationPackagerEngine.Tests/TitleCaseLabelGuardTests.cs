using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Decision D-103: Title Case for buttons, headers, menu items, check boxes, field labels, check names and window titles. Body text, messages,
/// tooltips, accessible names, the choices of a list, status text, stored values and the names of columns in a saved file stay as they are.
/// The helper is <see cref="TitleCaseRule"/>, the rule of the Settings headings.
/// </summary>
public sealed class TitleCaseLabelGuardTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string Root() => CatalogServiceTests.RepositoryRoot();

    private static IEnumerable<string> AllXaml() => Directory.EnumerateFiles(Path.Combine(Root(), "src", "ApplicationPackagerUI"), "*.xaml", SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    // The elements whose own text is a label, and the attribute that holds it.
    private static readonly Dictionary<string, string[]> LabelAttributes = new(StringComparer.Ordinal)
    {
        ["Button"] = ["Content"], ["ToggleButton"] = ["Content"], ["CheckBox"] = ["Content"], ["RadioButton"] = ["Content"], ["ToggleSwitch"] = ["Content", "OnContent", "OffContent"],
        ["Label"] = ["Content"], ["MenuItem"] = ["Header"], ["TabItem"] = ["Header"], ["Expander"] = ["Header"], ["CardExpander"] = ["Header"], ["GroupBox"] = ["Header"],
        ["DataGridTextColumn"] = ["Header"], ["DataGridTemplateColumn"] = ["Header"], ["DataGridCheckBoxColumn"] = ["Header"], ["GridViewColumn"] = ["Header"],
        ["Window"] = ["Title"], ["FluentWindow"] = ["Title"], ["Page"] = ["Title"]
    };

    // The elements whose child text is a label (a check box with a text block inside).
    private static readonly string[] ContentHosts = ["Button", "ToggleButton", "CheckBox", "RadioButton", "ToggleSwitch", "MenuItem"];

    private static readonly Regex LabelStyle = new(@"(FieldLabel|SettingLabel|EditorLabel|WbLabel|\bLabel\}|SectionHeader|SubHeader|CardTitle|AddHeading|ColumnHeader)", RegexOptions.Compiled);

    private static bool IsText(string? value) => value is { Length: > 0 } && !value.StartsWith('{') && value.Any(char.IsLetter);

    /// <summary>The visible label texts of one XAML file, each with the element that holds it.</summary>
    internal static IEnumerable<(string Where, string Text)> Labels(string file)
    {
        var name = Path.GetFileName(file);
        foreach (var element in XDocument.Load(file).Descendants())
        {
            var tag = element.Name.LocalName;
            if (LabelAttributes.TryGetValue(tag, out var attributes))
                foreach (var attribute in attributes)
                    if ((string?)element.Attribute(attribute) is { } value && IsText(value)) yield return ($"{name} {tag} {attribute}", value);

            if (ContentHosts.Contains(tag, StringComparer.Ordinal))
                foreach (var child in element.Descendants().Where(d => d.Name.LocalName is "TextBlock" or "Run" or "TrackedText"))
                    if ((string?)child.Attribute("Text") is { } text && IsText(text)) yield return ($"{name} {tag} text", text);

            if (tag is "TextBlock" or "TrackedText")
            {
                var style = (string?)element.Attribute("Style") ?? "";
                var text = (string?)element.Attribute("Text");
                if (!IsText(text)) continue;
                // A text of a label style that ends with a full stop is a sentence of body text.
                if (LabelStyle.IsMatch(style)) { if (!text!.TrimEnd().EndsWith('.') || text.TrimEnd().EndsWith("...")) yield return ($"{name} {style}", text!); }
                // A short text without a sentence mark and without a style is a label, for example "Label (Optional)".
                else if (style.Length == 0 && !element.Ancestors().Any(a => ContentHosts.Contains(a.Name.LocalName, StringComparer.Ordinal)) && Regex.Replace(text!, @"\([^)]*\)", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3 && !Regex.IsMatch(text!, @"[.!?;]"))
                    yield return ($"{name} short text", text!);
            }
        }
    }

    [Fact]
    public void EveryLabelOfTheXamlIsInTitleCase()
    {
        var problems = new List<string>();
        var count = 0;
        foreach (var file in AllXaml())
            foreach (var (where, text) in Labels(file))
            {
                count++;
                if (TitleCaseRule.Problem(text) is { } problem) problems.Add($"{where} '{text}': {problem}");
            }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.True(count > 1000, $"The scan found only {count} labels.");
    }

    [Theory]
    [InlineData("Default Cadence (Days)", null)]
    [InlineData("Neighbor/Default DP", null)]
    [InlineData("Non-Compliant", null)]
    [InlineData("Configuration Manager Console", null)]
    [InlineData("Service Name", null)]
    [InlineData("TCP Port", null)]
    [InlineData("Requirements & Variants", null)]
    [InlineData("Applies To", null)]
    [InlineData("Created by", null)]
    [InlineData("Up-to-Date", null)]
    [InlineData("64-bit Registry and File View", null)]
    [InlineData("Skip uberAgent Upgrade", null)]
    [InlineData("Hold Later Rings: A Run Creates the First Ring", null)]
    [InlineData("Estimated Runtime (A Number of Minutes)", null)]
    [InlineData("Default Cadence (days)", "lowercase letter")]
    [InlineData("Neighbor/default DP", "lowercase letter")]
    [InlineData("neighbor/Default DP", "lowercase letter")]
    [InlineData("Non-compliant", "lowercase letter")]
    [InlineData("Connect to the Configuration Manager console", null)]
    [InlineData("Configuration Manager Console", null)]
    [InlineData("Service name", "lowercase letter")]
    [InlineData("Install script", "lowercase letter")]
    [InlineData("Requirements & variants", "lowercase letter")]
    [InlineData("Install For All Users", "small word")]
    [InlineData("Deploy With Remediation", "small word")]
    [InlineData("Systems In Use", "small word")]
    [InlineData("Probe the content source paths of the deployment types", "lowercase letter")]
    public void TheRuleOfD103FindsASentenceCaseLabel(string text, string? problem)
    {
        var found = TitleCaseRule.Problem(text);

        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found);
    }

    [Fact]
    public void TheGuardSeesALabelThatIsInSentenceCase()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("apd-guard-").FullName, "Sample.xaml");
        try
        {
            File.WriteAllText(file, """
                <Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Title="Sample page">
                  <StackPanel>
                    <Button Content="Save settings" />
                    <CheckBox><TextBlock Text="Trust the server" /></CheckBox>
                    <TextBlock Text="Service name" Style="{StaticResource FieldLabel}" />
                    <TextBlock Text="Label (optional)" />
                    <DataGrid><DataGrid.Columns><DataGridTextColumn Header="Non-compliant" /></DataGrid.Columns></DataGrid>
                    <MenuItem Header="Copy the path" />
                    <TextBlock Text="This sentence is body text and is left alone." />
                  </StackPanel>
                </Page>
                """);

            var found = Labels(file).Where(l => TitleCaseRule.Problem(l.Text) is not null).Select(l => l.Text).ToList();

            Assert.Equal(["Sample page", "Save settings", "Trust the server", "Service name", "Label (optional)", "Non-compliant", "Copy the path"], found);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, recursive: true); }
    }

    // ---- Code ----

    private static readonly Regex CodeLabel = new(@"\b(Header|Title|Content|OnContent|OffContent)\s*=\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);

    [Fact]
    public void EveryHeaderTitleAndContentThatTheUiCodeSetsIsInTitleCase()
    {
        var problems = new List<string>();
        var ui = Path.Combine(Root(), "src", "ApplicationPackagerUI");
        foreach (var file in Directory.EnumerateFiles(ui, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            foreach (var line in File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))
                foreach (Match match in CodeLabel.Matches(line))
                {
                    var text = match.Groups[2].Value;
                    // A file name filter ("Text files (*.txt)|*.txt") is not a label.
                    if (!text.Any(char.IsLetter) || text.Contains('|') || text.Contains('{')) continue;
                    if (TitleCaseRule.Problem(text) is { } problem) problems.Add($"{Path.GetFileName(file)} {match.Groups[1].Value} '{text}': {problem}");
                }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryColumnOfTheApplicationSettingsGridAndEveryRequirementColumnIsInTitleCase()
    {
        var problems = ApplicationColumns.All.Select(c => (c.Header, Problem: TitleCaseRule.Problem(c.Header))).Where(x => x.Problem is not null).Select(x => $"'{x.Header}': {x.Problem}").ToList();

        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.True(ApplicationColumns.All.Count > 15);
    }

    [Fact]
    public void EveryCheckNameAndEveryAreaNameOfSiteHygieneIsInTitleCase()
    {
        var names = HygieneCatalog.Checks.Select(c => c.Title).Concat(HygieneAreas.All.Select(a => a.Title))
            .Concat(Enum.GetValues<HygieneFixKind>().Select(SiteHygieneLabels.FixTitle)).ToList();
        var problems = names.Select(n => (Name: n, Problem: TitleCaseRule.Problem(n))).Where(x => x.Problem is not null).Select(x => $"'{x.Name}': {x.Problem}").ToList();

        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.True(HygieneCatalog.Checks.Count > 50);
    }

    [Fact]
    public void TheCheckNamesOfTheDeploymentPageAndTheLabelsOfTheImportWindowAreInTitleCase()
    {
        string[] names =
        [
            DeploymentText.SuppressRestartLabel, DeploymentText.SuppressRestartShortLabel, SiteSettingsImport.GroupEnvironment,
            "Copy From (Site File)", "Copy From (Source Site)", "Copy Into (Target Site)", "Copy Into (Active Site)"
        ];
        var problems = names.Select(n => (Name: n, Problem: TitleCaseRule.Problem(n))).Where(x => x.Problem is not null).Select(x => $"'{x.Name}': {x.Problem}").ToList();

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    // ---- Definitions ----

    private static IEnumerable<(string File, JsonElement Parameter)> InstallerSettings()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src", "ApplicationPackagerEngine", "Definitions"), "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.TryGetProperty("InstallerSettings", out var settings) && settings.ValueKind == JsonValueKind.Array)
                foreach (var parameter in settings.EnumerateArray()) yield return (Path.GetFileName(file), parameter.Clone());
        }
    }

    [Fact]
    public void EveryFieldLabelAndEveryGroupOfAShippedDefinitionIsInTitleCase()
    {
        var problems = new List<string>();
        var count = 0;
        foreach (var (file, parameter) in InstallerSettings())
            foreach (var property in new[] { "Label", "Group" })
                if (parameter.TryGetProperty(property, out var value) && value.GetString() is { Length: > 0 } text)
                {
                    count++;
                    if (TitleCaseRule.Problem(text) is { } problem) problems.Add($"{file} {property} '{text}': {problem}");
                }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.True(count > 100, $"The scan found only {count} labels.");
    }

    [Theory]
    [InlineData("mariadb-server.json", "ServiceName", "Service Name")]
    [InlineData("mariadb-server.json", "Port", "TCP Port")]
    public void TheDefinitionKeepsTheKeyOfAFieldAndChangesOnlyItsLabel(string file, string key, string label)
    {
        var parameter = DefinitionFixture.Load(file).InstallerSettings!.Single(p => p.Key == key);

        Assert.Equal(label, parameter.Label);
    }

    [Fact]
    public void ADefinitionThatAnEarlierReleaseSavedWithTheOldLabelsStillLoadsAndBuildsTheSameCommandLine()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Definitions", "mariadb-server.json");
        var shipped = File.ReadAllText(path);
        var saved = shipped.Replace("\"Service Name\"", "\"Service name\"").Replace("\"TCP Port\"", "\"TCP port\"");
        Assert.NotEqual(shipped, saved);

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var old = JsonSerializer.Deserialize<AppDefinition>(saved, options)!;
        var current = DefinitionFixture.Load("mariadb-server.json");
        var values = new Dictionary<string, string> { ["ServiceName"] = "MariaDB2", ["Port"] = "3307" };

        Assert.Equal(["Service name", "TCP port"], old.InstallerSettings!.Select(p => p.Label));
        Assert.Equal(current.InstallerSettings!.Select(p => p.Key), old.InstallerSettings!.Select(p => p.Key));
        Assert.Equal(StagingService.ResolveInstallerArgs(current.InstallArgs, current.InstallerSettings, values), StagingService.ResolveInstallerArgs(old.InstallArgs, old.InstallerSettings, values));
    }

    [Fact]
    public void EveryShippedDefinitionStillLoadsAndKeepsItsKeysAndItsOptions()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var files = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Definitions"), "*.json").ToList();
        Assert.True(files.Count > 300);
        foreach (var file in files)
        {
            var definition = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(file), options);
            Assert.NotNull(definition);
            var keys = definition!.InstallerSettings?.Select(p => p.Key).ToList() ?? [];
            Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
            Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k), file));
        }
    }

    // ---- Saved data ----

    [Theory]
    [InlineData("Estimated Runtime (Min)", "Estimated runtime (min)")]
    [InlineData("Maximum Runtime (Min)", "Maximum runtime (min)")]
    [InlineData("Check Interval (Days)", "Check interval (days)")]
    [InlineData("Cadence (Days)", "Cadence (days)")]
    [InlineData("OS Build (Minimum)", "OS build (minimum)")]
    public void AColumnThatTheGridShowsInTitleCaseIsStillSavedUnderTheNameOfRelease20261215_79(string header, string saved)
    {
        Assert.Equal(saved, ApplicationColumns.LayoutName(header));
    }
}
