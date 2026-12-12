using System.Globalization;
using System.Text;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Services.Logging;

namespace ApplicationPackagerEngine.Services;

public sealed record FailedApplicationDeployment(
    int AssignmentId,
    string AssignmentUniqueId,
    string Application,
    string Collection,
    string CollectionId,
    string Purpose,
    int FailedDevices);

public sealed record FailedApplicationDevice(
    string Application,
    string Collection,
    string CollectionId,
    uint MachineId,
    string MachineName,
    string UserName,
    string DeploymentType,
    string Failure,
    int EnforcementState,
    uint ErrorCode,
    string StartTime,
    int AssignmentId,
    string AssignmentUniqueId)
{
    public string ErrorCodeHex => $"0x{ErrorCode:X8}";

    /// <summary>The text of the error code, or empty when it has no known text.</summary>
    public string ErrorText { get; init; } = "";
}

public interface IFailedApplicationDeploymentService
{
    Task<IReadOnlyList<FailedApplicationDeployment>> ListAsync(CancellationToken ct);
    Task<IReadOnlyList<FailedApplicationDevice>> ListDevicesAsync(string assignmentUniqueId, CancellationToken ct);
    string ExportCsv(IReadOnlyList<FailedApplicationDevice> rows, string path);
}

/// <summary>Reads failed application deployments and their error assets without changing ConfigMgr.</summary>
public sealed class FailedApplicationDeploymentService(IConfigMgrSession session, IAppLog? log = null, ErrorTextService? errorText = null)
    : IFailedApplicationDeploymentService
{
    private readonly ErrorTextService _errorText = errorText ?? ErrorTextService.Default;
    private const string LogArea = DeploymentService.LogArea;
    private static readonly ConfigMgrScript Script = ConfigMgrScript.FromResource(
        "ApplicationPackagerEngine.Services.Deployments.Scripts.FailedApplicationDeployments.ps1");

    private sealed record DeploymentRow(int AssignmentId, string? AssignmentUniqueId, string? Application, string? Collection,
        string? CollectionId, string? Purpose, int FailedDevices);

    private sealed record DeviceRow(string? Application, string? Collection, string? CollectionId, string? MachineName,
        uint MachineId, string? UserName, string? DeploymentType, string? Failure, int EnforcementState, uint ErrorCode, string? StartTime,
        int AssignmentId, string? AssignmentUniqueId);

    public async Task<IReadOnlyList<FailedApplicationDeployment>> ListAsync(CancellationToken ct)
    {
        var rows = await ReadAsync<DeploymentRow>(new ConfigMgrParameters { { "Operation", "List" } }, ct).ConfigureAwait(false);
        return rows
            .Where(row => !string.IsNullOrWhiteSpace(row.AssignmentUniqueId))
            .Select(row => new FailedApplicationDeployment(row.AssignmentId, row.AssignmentUniqueId!, row.Application ?? "",
                row.Collection ?? "", row.CollectionId ?? "", row.Purpose ?? "Unknown", row.FailedDevices))
            .OrderBy(row => row.Application, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.Collection, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.AssignmentId)
            .ToList();
    }

    public async Task<IReadOnlyList<FailedApplicationDevice>> ListDevicesAsync(string assignmentUniqueId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assignmentUniqueId);
        var rows = await ReadAsync<DeviceRow>(new ConfigMgrParameters
        {
            { "Operation", "Devices" },
            { "AssignmentUniqueID", assignmentUniqueId }
        }, ct).ConfigureAwait(false);
        return rows
            .Where(row => !string.IsNullOrWhiteSpace(row.MachineName))
            .Select(row => new FailedApplicationDevice(row.Application ?? "", row.Collection ?? "", row.CollectionId ?? "",
                row.MachineId, row.MachineName!, row.UserName ?? "", row.DeploymentType ?? "", row.Failure ?? "Error", row.EnforcementState,
                row.ErrorCode, row.StartTime ?? "", row.AssignmentId, row.AssignmentUniqueId ?? assignmentUniqueId)
            { ErrorText = _errorText.Text(row.ErrorCode) })
            .OrderBy(row => row.MachineName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.DeploymentType, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<IReadOnlyList<T>> ReadAsync<T>(ConfigMgrParameters parameters, CancellationToken ct)
    {
        try
        {
            var result = await session.InvokeAsync(Script, parameters, ct).ConfigureAwait(false);
            return result.As<T>();
        }
        catch (ConfigMgrSessionException ex)
        {
            log?.Warning(LogArea, $"Reading failed application deployment data failed ({ex.Failure}).");
            throw;
        }
        catch (System.Text.Json.JsonException ex)
        {
            log?.Warning(LogArea, $"ConfigMgr returned failed application deployment data that could not be read ({ex.GetType().Name}).");
            throw new DeploymentServiceException("ConfigMgr returned data that could not be read. The log has the details.");
        }
    }

    public string ExportCsv(IReadOnlyList<FailedApplicationDevice> rows, string path)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (rows.Count == 0) throw new DeploymentServiceException("There are no failed devices to export.");

        var columns = new (string Name, Func<FailedApplicationDevice, string> Value)[]
        {
            ("Application", row => row.Application),
            ("Collection", row => row.Collection),
            ("CollectionID", row => row.CollectionId),
            ("MachineID", row => row.MachineId.ToString(CultureInfo.InvariantCulture)),
            ("MachineName", row => row.MachineName),
            ("UserName", row => row.UserName),
            ("DeploymentType", row => row.DeploymentType),
            ("Failure", row => row.Failure),
            ("EnforcementState", row => row.EnforcementState.ToString(CultureInfo.InvariantCulture)),
            ("ErrorCode", row => row.ErrorCode.ToString(CultureInfo.InvariantCulture)),
            ("ErrorCodeHex", row => row.ErrorCodeHex),
            ("ErrorText", row => row.ErrorText),
            ("StartTime", row => row.StartTime),
            ("AssignmentID", row => row.AssignmentId.ToString(CultureInfo.InvariantCulture)),
            ("AssignmentUniqueID", row => row.AssignmentUniqueId)
        };

        var text = new StringBuilder();
        text.AppendLine(string.Join(",", columns.Select(column => EscapeCsv(column.Name))));
        foreach (var row in rows)
            text.AppendLine(string.Join(",", columns.Select(column => EscapeCsv(column.Value(row)))));
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
        log?.Info(LogArea, $"Exported {rows.Count} failed application deployment rows to CSV.");
        return fullPath;
    }

    private static string EscapeCsv(string value)
    {
        var firstNonWhitespace = 0;
        while (firstNonWhitespace < value.Length && char.IsWhiteSpace(value[firstNonWhitespace])) firstNonWhitespace++;
        var startsWithFormula = firstNonWhitespace < value.Length && value[firstNonWhitespace] is '=' or '+' or '-' or '@';
        var startsWithControl = value.Length > 0 && value[0] is '\t' or '\r' or '\n';
        var safeValue = startsWithFormula || startsWithControl ? "'" + value : value;
        return "\"" + safeValue.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
