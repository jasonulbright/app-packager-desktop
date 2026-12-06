using System.Text.Json;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Windows PowerShell 5.1 reads every shipped definition. Its JSON reader refuses an empty property name and two names
/// of one object that differ only in case, both of which the readers of the app accept.
/// </summary>
public sealed class ShippedDefinitionWindowsPowerShellTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Definitions");

    private static IReadOnlyList<string> EmptyNames(string json)
    {
        var found = new List<string>();
        using var document = JsonDocument.Parse(json);
        Walk(document.RootElement, "$", found);
        return found;
    }

    private static void Walk(JsonElement element, string path, List<string> found)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray()) Walk(item, $"{path}[{index++}]", found);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Length == 0) found.Add(path);
            Walk(property.Value, $"{path}.{property.Name}", found);
        }
    }

    /// <summary>One line for each file that Windows PowerShell 5.1 cannot read, then the number of files read.</summary>
    private static async Task<string[]> Read(string folder)
    {
        var run = await WindowsPowerShellHost.RunAsync($$"""
            $count = 0
            foreach ($file in Get-ChildItem -LiteralPath '{{folder.Replace("'", "''")}}' -Filter *.json -File) {
                try { $null = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file.FullName)) -ErrorAction Stop; $count++ }
                catch { "$($file.Name): $($_.Exception.Message -replace '\s+', ' ')" }
            }
            "read $count"
            """, null, default);
        Assert.True(run.ExitCode == 0, run.StdErr);
        return run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    [Fact]
    public async Task WindowsPowerShellReadsEveryShippedDefinition()
    {
        var files = Directory.GetFiles(Folder, "*.json");
        Assert.NotEmpty(files);

        Assert.Equal([$"read {files.Length}"], await Read(Folder));
    }

    [Fact]
    public void NoShippedDefinitionHasAnEmptyPropertyName()
    {
        var failures = Directory.GetFiles(Folder, "*.json")
            .SelectMany(file => EmptyNames(File.ReadAllText(file)).Select(path => $"{Path.GetFileName(file)}: {path}"))
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData("""{ "ValueMaps": { "Detect": { "": "a" } } }""", "$.ValueMaps.Detect")]
    [InlineData("""{ "InstallerSettings": [ { "ValueMap": { "": "a" } } ] }""", "$.InstallerSettings[0].ValueMap")]
    public async Task BothChecksFindAnEmptyPropertyName(string json, string path)
    {
        Assert.Equal([path], EmptyNames(json));
        var folder = Directory.CreateTempSubdirectory("apkg-json51-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "bad.json"), json);

            var lines = await Read(folder);

            Assert.Equal(2, lines.Length);
            Assert.StartsWith("bad.json: ", lines[0]);
            Assert.Equal("read 0", lines[1]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
