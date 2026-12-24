using System.Text.Json;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.DetectionTester;
using ApplicationPackagerEngine.Tests.MaintenanceWindows;

namespace ApplicationPackagerEngine.Tests.Collections;

public sealed class QueryTemplateStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-qtemplates-" + Guid.NewGuid().ToString("N"));

    private string Folder => Path.Combine(_root, "Templates");

    public void Dispose()
    {
        try
        {
            foreach (var link in Directory.Exists(_root) ? Directory.GetDirectories(_root) : [])
                if (File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(link);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private string Write(string name, string content)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>One shipped template file as the build embeds it, counted here from the JSON text and not through the store.</summary>
    private sealed record ShippedFile(string Name, int Templates, int WithParameters);

    private const string ResourcePrefix = "ApplicationPackagerEngine.Services.Collections.Templates.";

    private const string OperationalFile = "operational-collections";

    private const string ParameterizedFile = "parameterized-templates";

    // The store reads the names of the properties in any letter case, so this reader does too.
    private static JsonElement? Property(JsonElement item, string name)
    {
        foreach (var property in item.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    private static string? Text(JsonElement item, string name) =>
        Property(item, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static bool HasAParameterOfItsQuery(JsonElement item)
    {
        var query = Text(item, "Query") ?? Text(item, "Expression") ?? "";
        if (Property(item, "Parameters") is not { ValueKind: JsonValueKind.Array } parameters) return false;
        return parameters.EnumerateArray()
            .Select(p => p.ValueKind == JsonValueKind.String ? p.GetString() : p.ValueKind == JsonValueKind.Object ? Text(p, "Placeholder") : null)
            .Any(placeholder => !string.IsNullOrWhiteSpace(placeholder) && query.Contains(placeholder, StringComparison.Ordinal));
    }

    /// <summary>
    /// The source of truth for every count of this class: the template files that the engine assembly embeds. A template counts when it has a name and a query,
    /// and it has parameters when a placeholder of its list stands in its query. A file that gains or loses a template changes these numbers, and no test of
    /// this class holds a number of its own.
    /// </summary>
    private static readonly Lazy<IReadOnlyList<ShippedFile>> ShippedFiles = new(() =>
    {
        var assembly = typeof(QueryTemplateStore).Assembly;
        var files = new List<ShippedFile>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var document = JsonDocument.Parse(stream);
            var templates = document.RootElement.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(Text(item, "Name")) && !string.IsNullOrWhiteSpace(Text(item, "Query") ?? Text(item, "Expression")))
                .ToList();
            files.Add(new ShippedFile(resource[ResourcePrefix.Length..^".json".Length], templates.Count, templates.Count(HasAParameterOfItsQuery)));
        }
        return files;
    });

    /// <summary>The number of templates in the shipped files.</summary>
    private static int ShippedCount => ShippedFiles.Value.Sum(f => f.Templates);

    private static ShippedFile Shipped(string name) => ShippedFiles.Value.Single(f => f.Name == name);

    [Fact]
    public void EveryShippedTemplateLoadsWithoutAUserFolder()
    {
        var store = new QueryTemplateStore(Folder);
        var all = store.All();

        // The two files of the release are embedded and neither is empty: a count of zero on both sides would prove nothing.
        Assert.True(Shipped(OperationalFile).Templates > 0, "The operational file holds no template.");
        Assert.True(Shipped(ParameterizedFile).Templates > 0, "The parameterized file holds no template.");
        Assert.Equal(ShippedCount, all.Count);
        Assert.All(all, t => Assert.True(t.IsShipped));
        Assert.Equal(all.Count, all.Select(t => t.Id).Distinct().Count());
        foreach (var file in ShippedFiles.Value)
            Assert.True(file.Templates == all.Count(t => t.Id.StartsWith($"shipped:{file.Name}:", StringComparison.Ordinal)),
                $"{file.Name}.json holds {file.Templates} templates, the store has {all.Count(t => t.Id.StartsWith($"shipped:{file.Name}:", StringComparison.Ordinal))}.");
        Assert.All(all.Where(t => t.Id.Contains("operational", StringComparison.Ordinal)), t => Assert.Empty(t.Parameters));
        Assert.Equal(0, Shipped(OperationalFile).WithParameters);
        Assert.True(Shipped(ParameterizedFile).WithParameters > 0, "No parameterized template has a parameter.");
        Assert.Equal(ShippedFiles.Value.Sum(f => f.WithParameters), all.Count(t => t.Parameters.Count > 0));
        Assert.All(all, t => Assert.Null(WqlGuard.Check(t.Expression)));
        Assert.Null(store.Message);
    }

    // The guide states the counts of the shipped templates and names this class as their check. The numbers come from the files, so a file that changes makes the
    // test ask for the new numbers in the pages.
    [Fact]
    public void TheGuidePagesStateTheCountsOfTheShippedTemplateFiles()
    {
        var root = ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot();
        var total = ShippedCount;
        var operational = Shipped(OperationalFile).Templates;
        var parameterized = Shipped(ParameterizedFile);
        Assert.Equal(total, operational + parameterized.Templates);

        var reference = File.ReadAllText(Path.Combine(root, "docs", "reference", "shipped-content.md"));
        Assert.Contains($"| Collection query templates | {total} |", reference);
        Assert.Contains($"The Templates tab lists {total} shipped templates.", reference);
        Assert.Contains($"- `{OperationalFile}.json`: {operational} templates without parameters.", reference);
        Assert.Contains($"- `{ParameterizedFile}.json`: {parameterized.Templates} templates. {parameterized.WithParameters} of them have parameters.", reference);
        Assert.Contains($"The test `QueryTemplateStoreTests` asserts {total}, {operational}, {parameterized.Templates} and {parameterized.WithParameters}.", reference);

        var guide = File.ReadAllText(Path.Combine(root, "docs", "tools", "collections-queries.md"));
        Assert.Contains($"The Templates tab holds {total} shipped query templates", guide);
        Assert.Contains($"\"{total} templates\" or \"<n> of {total} templates\"", guide);
        Assert.Contains($"The Templates tab holds {total} shipped templates: {operational} operational templates without parameters and {parameterized.Templates} parameterized templates, of which {parameterized.WithParameters} have parameters.", guide);
    }

    [Fact]
    public void AParameterizedTemplateKeepsItsPlaceholdersLabelsAndDefaults()
    {
        var template = new QueryTemplateStore(Folder).All().First(t => t.Parameters.Count > 0);
        Assert.All(template.Parameters, p => Assert.Contains(p, template.Expression));
        Assert.Equal(template.Parameters, template.ParameterDetails!.Select(d => d.Placeholder).ToList());
        Assert.All(template.ParameterDetails!, d => Assert.False(string.IsNullOrWhiteSpace(d.Label)));
        Assert.False(string.IsNullOrWhiteSpace(template.Description));
        Assert.False(string.IsNullOrWhiteSpace(template.LimitingCollectionName));
    }

    [Fact]
    public void UserTemplatesFollowTheShippedOnesAndUnknownPropertiesAreIgnored()
    {
        Write("mine.json", """
            [
              { "Name": "My laptops", "Category": "Mine", "Query": "select * from SMS_R_System where Name like 'LT%'", "Colour": "blue" },
              { "Name": "By user", "Expression": "select * from SMS_R_System where LastLogonUserName = {User}", "Parameters": ["{User}", "{Unused}"] },
              { "Name": "No query" }
            ]
            """);
        Write("single.json", """{ "name": "Single", "query": "select * from SMS_R_System" }""");

        var store = new QueryTemplateStore(Folder);
        var all = store.All();

        // Three of the four user entries are templates: the entry without a query is not one.
        Assert.Equal(ShippedCount + 3, all.Count);
        var user = all.Skip(ShippedCount).ToList();
        Assert.All(user, t => Assert.False(t.IsShipped));
        Assert.All(user, t => Assert.StartsWith("user:", t.Id));
        Assert.Equal(["{User}"], user.Single(t => t.Name == "By user").Parameters);
        Assert.Equal("Other", user.Single(t => t.Name == "Single").Category);
        Assert.Null(store.Message);
    }

    [Fact]
    public void ACorruptOrOversizedFileIsSkippedAndNamedInTheMessage()
    {
        Write("broken.json", "{ \"Name\": ");
        Write("empty.json", "[]");
        using (var stream = File.Create(Path.Combine(Folder, "huge.json")))
            stream.SetLength(QueryTemplateStore.MaxUserFileBytes + 1);
        Write("good.json", """{ "Name": "Good", "Query": "select * from SMS_R_System" }""");

        var store = new QueryTemplateStore(Folder);
        var all = store.All();

        // Only good.json gives a template.
        Assert.Equal(ShippedCount + 1, all.Count);
        Assert.Contains("broken.json (not valid JSON)", store.Message);
        Assert.Contains("huge.json (larger than 4 MB)", store.Message);
        Assert.Contains("empty.json", store.Message);
        Assert.StartsWith("3 user template files were skipped", store.Message);
        Assert.DoesNotContain(_root, store.Message);
    }

    [Fact]
    public void TheShippedInfrastructureTemplatesUseTheConfigMgrCategoryLabel()
    {
        var shipped = new QueryTemplateStore(Folder).All();
        // The infrastructure templates are the ones whose name starts with "SCCM | ". Each of them has the label, and no other template has it.
        var infrastructure = shipped.Where(t => t.Name.StartsWith("SCCM | ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(infrastructure);
        Assert.All(infrastructure, t => Assert.Equal("ConfigMgr Infrastructure", t.Category));
        Assert.Equal(infrastructure.Count, shipped.Count(t => t.Category == "ConfigMgr Infrastructure"));
        Assert.DoesNotContain(shipped, t => t.Category == "SCCM Infrastructure");
        Assert.All(shipped.Where(t => t.Category == "ConfigMgr Infrastructure"), t => Assert.StartsWith("SCCM | ", t.Name));
    }

    [Fact]
    public void AUserTemplateNeverReplacesAShippedOne()
    {
        var shipped = new QueryTemplateStore(Folder).All()[0];
        Write("same.json", $$"""{ "Name": "{{shipped.Name}}", "Category": "{{shipped.Category}}", "Query": "select * from SMS_R_System where Name = 'x'" }""");

        var all = new QueryTemplateStore(Folder).All();
        Assert.Equal(shipped, all[0]);
        Assert.Equal(2, all.Count(t => t.Name == shipped.Name));
    }

    [Fact]
    public void AUserFolderThatIsAJunctionIsNotRead()
    {
        var target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "t.json"), """{ "Name": "Linked", "Query": "select * from SMS_R_System" }""");
        Directory.CreateDirectory(_root);
        Junctions.Create(Folder, target);

        var store = new QueryTemplateStore(Folder);
        Assert.Equal(ShippedCount, store.All().Count);
        Assert.Contains("junction or symbolic link", store.Message);
    }

    [Fact]
    public void AUserFileThatIsALinkIsSkippedWhenTheSystemAllowsFileLinks()
    {
        var target = Path.Combine(_root, "target.json");
        Directory.CreateDirectory(_root);
        File.WriteAllText(target, """{ "Name": "Linked", "Query": "select * from SMS_R_System" }""");
        Directory.CreateDirectory(Folder);
        try
        {
            File.CreateSymbolicLink(Path.Combine(Folder, "link.json"), target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        var store = new QueryTemplateStore(Folder);
        Assert.Equal(ShippedCount, store.All().Count);
        Assert.Contains("link.json (a link)", store.Message);
    }

    [Fact]
    public void LoadingLogsCountsOnly()
    {
        Write("mine.json", """{ "Name": "Secret name", "Query": "select * from SMS_R_System where Name = 'secret'" }""");
        var log = new RecordingLog();
        new QueryTemplateStore(Folder, log).All();
        Assert.Contains(log.Lines, l => l.Contains($"{ShippedCount} shipped and 1 user"));
        Assert.DoesNotContain(log.Lines, l => l.Contains("secret", StringComparison.OrdinalIgnoreCase));
    }
}
