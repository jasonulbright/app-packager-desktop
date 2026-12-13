using System.Text.Json;
using System.Xml.Linq;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.Deployments;

public sealed class FailedApplicationDeploymentServiceTests
{
    [Fact]
    public async Task ListsFailedAssignmentsAndMapsTheirDeviceCounts()
    {
        var session = new RecordingSession(Result(
            new { AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_22", Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", Purpose = "Required", FailedDevices = 2 },
            new { AssignmentId = 23, AssignmentUniqueId = "ScopeId_A/Assignment_23", Application = "Tool", Collection = "Broad", CollectionId = "ABC00023", Purpose = "Available", FailedDevices = 1 }));
        var service = new FailedApplicationDeploymentService(session);

        var rows = await service.ListAsync(CancellationToken.None);

        Assert.Equal(2, rows.Count);
        Assert.Equal("ScopeId_A/Assignment_23", rows[0].AssignmentUniqueId);
        Assert.Equal(1, rows[0].FailedDevices);
        Assert.Equal(2, rows[1].FailedDevices);
        Assert.Equal("List", session.Parameters!["Operation"]);
        Assert.Contains("SMS_AppDeploymentStatus WHERE StatusType = 5", session.Script!.Text);
        Assert.Contains("SELECT AssignmentUniqueID, MachineID FROM SMS_AppDeploymentErrorAssetDetails", session.Script.Text);
        Assert.Contains("HashSet[uint32]", session.Script.Text);
    }

    [Fact]
    public async Task ListsDeviceErrorRowsWithoutEmbeddingAssignmentIdsInScriptText()
    {
        var session = new RecordingSession(Result(new
        {
            Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", MachineId = 71u, MachineName = "PC01", UserName = "CONTOSO\\user",
            DeploymentType = "Install", Failure = "General failure", EnforcementState = 6, ErrorCode = 2147500037u,
            StartTime = "2026-12-09T10:00:00", AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_'22"
        }));
        var service = new FailedApplicationDeploymentService(session);

        var rows = await service.ListDevicesAsync("ScopeId_A/Assignment_'22", CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal("0x80004005", row.ErrorCodeHex);
        Assert.Equal("ScopeId_A/Assignment_'22", session.Parameters!["AssignmentUniqueID"]);
        Assert.Contains("$AssignmentUniqueID.Replace('\\', '\\\\').Replace(\"'\", \"\\'\")", session.Script!.Text);
        Assert.DoesNotContain("ScopeId_A/Assignment_'22", session.Script.Text);
        Assert.Equal(71u, row.MachineId);
    }

    [Fact]
    public async Task GivesEachDeviceRowTheTextOfItsErrorCodeAndExportsItAsText()
    {
        var session = new RecordingSession(Result(new
        {
            Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", MachineId = 71u, MachineName = "PC01", UserName = "",
            DeploymentType = "Install", Failure = "Install failed", EnforcementState = 5002, ErrorCode = 2278556452u,
            StartTime = "", AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_22"
        }));
        var asked = new List<string>();
        var service = new FailedApplicationDeploymentService(session, errorText: new ErrorTextService(code =>
        {
            asked.Add(code);
            return "=Not detected, \"after\" installation.";
        }));
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");

        try
        {
            var row = Assert.Single(await service.ListDevicesAsync("ScopeId_A/Assignment_22", CancellationToken.None));
            Assert.Equal("=Not detected, \"after\" installation.", row.ErrorText);
            Assert.Equal(["-2016410844"], asked);

            service.ExportCsv([row], path);
            var csv = File.ReadAllText(path);
            Assert.Contains("\"ErrorCodeHex\",\"ErrorText\",\"StartTime\"", csv);
            Assert.Contains("\"0x87D00324\",\"'=Not detected, \"\"after\"\" installation.\"", csv);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void TheFailedDevicesGridShowsTheErrorTextBesideTheCodeTrimmedWithATooltip()
    {
        var window = XDocument.Load(Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI", "Views", "Windows", "FailedApplicationDeploymentsWindow.xaml"));
        var headers = window.Descendants().Where(e => e.Name.LocalName == "DataGridTextColumn").Select(e => (string?)e.Attribute("Header")).ToList();
        Assert.Equal(headers.IndexOf("Error Code") + 1, headers.IndexOf("Error Text"));
        // The four leading columns fit the grid at the default window width, so the text shows without scrolling.
        Assert.Equal(["Device", "Failure", "Error Code", "Error Text"], headers.SkipWhile(h => h != "Device").Take(4));

        var column = window.Descendants().Single(e => e.Name.LocalName == "DataGridTextColumn" && (string?)e.Attribute("Header") == "Error Text");
        Assert.Equal("{Binding ErrorText}", (string?)column.Attribute("Binding"));
        var setters = column.Descendants().Where(e => e.Name.LocalName == "Setter").ToList();
        Assert.Contains(setters, s => (string?)s.Attribute("Property") == "TextTrimming" && (string?)s.Attribute("Value") == "CharacterEllipsis");
        Assert.Contains(setters, s => (string?)s.Attribute("Property") == "ToolTip" && (string?)s.Attribute("Value") == "{Binding Text, RelativeSource={RelativeSource Self}}");
    }

    [Fact]
    public async Task NamesTheApplicationEnforcementErrorStatesAndNotTheUpdateStates()
    {
        var session = new RecordingSession(Result());
        var service = new FailedApplicationDeploymentService(session);

        await service.ListDevicesAsync("ScopeId_A/Assignment_22", CancellationToken.None);

        // A failed application on CLIENT01 reported state 5002 (the application states of the ConfigMgr state messages, 5000 to 5014).
        Assert.Contains("5002 { 'Install failed' }", session.Script!.Text);
        Assert.Contains("5001 { 'Evaluation failed' }", session.Script.Text);
        Assert.Contains("5014 { 'OS not supported' }", session.Script.Text);
        Assert.Contains("default { 'Error (state ' + [int]$row.EnforcementState + ')' }", session.Script.Text);
        Assert.DoesNotContain("Failed to install update", session.Script.Text);
        Assert.DoesNotContain("General failure", session.Script.Text);
        // The start time leaves the script as text: a DateTime reached the CSV as /Date(...)/ on the lab.
        Assert.Contains("StartTime = if ($row.StartTime -is [datetime]) { $row.StartTime.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'", session.Script.Text);
        Assert.DoesNotContain("StartTime = $row.StartTime\n", session.Script.Text.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task KeepsDifferentResourcesWithTheSameMachineNameDistinct()
    {
        var session = new RecordingSession(Result(
            new { Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", MachineId = 71u, MachineName = "PC01", UserName = "", DeploymentType = "Install", Failure = "General failure", EnforcementState = 6, ErrorCode = 1u, StartTime = "", AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_22" },
            new { Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", MachineId = 72u, MachineName = "PC01", UserName = "", DeploymentType = "Install", Failure = "General failure", EnforcementState = 6, ErrorCode = 1u, StartTime = "", AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_22" },
            new { Application = "Tool", Collection = "Pilot", CollectionId = "ABC00022", MachineId = 71u, MachineName = "pc01", UserName = "", DeploymentType = "Repair", Failure = "General failure", EnforcementState = 6, ErrorCode = 1u, StartTime = "", AssignmentId = 22, AssignmentUniqueId = "ScopeId_A/Assignment_22" }));
        var service = new FailedApplicationDeploymentService(session);

        var rows = await service.ListDevicesAsync("ScopeId_A/Assignment_22", CancellationToken.None);

        Assert.Equal(new uint[] { 71, 72, 71 }, rows.Select(row => row.MachineId));
        Assert.Contains("MachineID, MachineName", session.Script!.Text);
    }

    [Fact]
    public void ExportsDeviceRowsAsCsvAndRefusesAnEmptyExport()
    {
        var row = new FailedApplicationDevice("Tool", "Pilot, A", "ABC00022", 71, "PC01", "CONTOSO\\user", "Install",
            "General failure", 6, 2147500037u, "2026-12-09T10:00:00", 22, "ScopeId_A/Assignment_22");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
        var service = new FailedApplicationDeploymentService(new RecordingSession(Result()));

        try
        {
            Assert.Equal(path, service.ExportCsv([row], path));
            var csv = File.ReadAllText(path);
            Assert.Contains("\"Collection\",\"CollectionID\",\"MachineID\"", csv);
            Assert.Contains("\"Pilot, A\"", csv);
            Assert.Contains("\"0x80004005\"", csv);
            Assert.Throws<DeploymentServiceException>(() => service.ExportCsv([], path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void PreservesTheExistingReportWhenReplacingItFailsAndRemovesTheTemporaryFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, "report.csv");
        File.WriteAllText(destination, "existing report");
        var row = new FailedApplicationDevice("Tool", "Pilot", "ABC00022", 71, "PC01", "CONTOSO\\user", "Install",
            "General failure", 6, 1u, "2026-12-09T10:00:00", 22, "ScopeId_A/Assignment_22");
        var service = new FailedApplicationDeploymentService(new RecordingSession(Result()));

        try
        {
            using (new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var error = Record.Exception(() => service.ExportCsv([row], destination));
                Assert.True(error is IOException or UnauthorizedAccessException,
                    $"A locked destination should reject replacement, but the call returned {error?.GetType().Name ?? "no error"}.");
            }
            Assert.Equal("existing report", File.ReadAllText(destination));
            Assert.Equal(new[] { destination }, Directory.EnumerateFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportsFormulaPrefixedAndControlPrefixedValuesAsText()
    {
        var row = new FailedApplicationDevice("=1+1", "\t=1+1", "ABC00022", 71, "\t", "CONTOSO\\user", "Install",
            "+1", 6, 2147500037u, "2026-12-09T10:00:00", 22, "ScopeId_A/Assignment_22");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
        var service = new FailedApplicationDeploymentService(new RecordingSession(Result()));

        try
        {
            service.ExportCsv([row], path);
            var csv = File.ReadAllText(path);
            Assert.Contains("\"'=1+1\"", csv);
            Assert.Contains("\"'\t=1+1\"", csv);
            Assert.Contains("\"'\t\"", csv);
            Assert.Contains("\"'+1\"", csv);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static ConfigMgrCommandResult Result(params object[] values)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(values));
        return new ConfigMgrCommandResult(document.RootElement.EnumerateArray().Select(item => item.Clone()).ToList(), []);
    }

    private sealed class RecordingSession(ConfigMgrCommandResult result) : IConfigMgrSession
    {
        public ConfigMgrScript? Script { get; private set; }
        public ConfigMgrParameters? Parameters { get; private set; }

        public Task<ConfigMgrCommandResult> InvokeAsync(ConfigMgrScript script, ConfigMgrParameters? parameters = null,
            CancellationToken ct = default, TimeSpan? timeout = null)
        {
            Script = script;
            Parameters = parameters;
            return Task.FromResult(result);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
