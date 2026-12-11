using System.Collections.ObjectModel;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Logging;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerUI.ViewModels.Windows;

public sealed partial class FailedApplicationDeploymentsViewModel(
    IFailedApplicationDeploymentService service,
    IAppLog log,
    Func<string?> chooseCsvPath) : ObservableObject
{
    public const string ReadFailed = "The failed deployments could not be read. The log has the details.";
    public const string DevicesFailed = "The failed devices could not be read. The log has the details.";

    private readonly IFailedApplicationDeploymentService _service = service;
    private readonly IAppLog _log = log;
    private readonly Func<string?> _chooseCsvPath = chooseCsvPath;
    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _deviceCts;
    private int _generation;
    private int _deviceRequestId;

    public ObservableCollection<FailedApplicationDeployment> Deployments { get; } = [];
    public ObservableCollection<FailedApplicationDevice> Devices { get; } = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCsvCommand))]
    private bool _isLoadingDevices;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _deviceStatusMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCsvCommand))]
    private FailedApplicationDeployment? _selectedDeployment;

    partial void OnSelectedDeploymentChanged(FailedApplicationDeployment? value)
    {
        _ = LoadDevicesAsync(value);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var generation = ++_generation;
        _listCts?.Cancel();
        CancelDeviceRequest();
        using var cts = new CancellationTokenSource();
        _listCts = cts;
        IsLoading = true;
        StatusMessage = "Reading failed application deployments.";
        try
        {
            var rows = await _service.ListAsync(cts.Token);
            if (generation != _generation) return;
            SelectedDeployment = null;
            Deployments.Clear();
            Devices.Clear();
            foreach (var row in rows) Deployments.Add(row);
            SelectedDeployment = Deployments.FirstOrDefault();
            StatusMessage = rows.Count == 0 ? "No failed application deployments were found." : $"{rows.Count} failed application deployments.";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception)
        {
            // The log gets every failure; only the status of a request that is still current changes.
            _log.Warning(DeploymentShared.LogArea, "Failed application deployments: a read failed.");
            if (generation != _generation) return;
            StatusMessage = ReadFailed;
            await LoadDevicesAsync(SelectedDeployment);
        }
        finally
        {
            if (ReferenceEquals(_listCts, cts)) _listCts = null;
            if (generation == _generation) IsLoading = false;
        }
    }

    private async Task LoadDevicesAsync(FailedApplicationDeployment? deployment)
    {
        var generation = _generation;
        CancelDeviceRequest();
        if (deployment is null)
        {
            DeviceStatusMessage = "Select a deployment to list its failed devices.";
            return;
        }

        var requestId = ++_deviceRequestId;
        using var cts = new CancellationTokenSource();
        _deviceCts = cts;
        IsLoadingDevices = true;
        DeviceStatusMessage = "Reading failed devices.";
        try
        {
            var rows = await _service.ListDevicesAsync(deployment.AssignmentUniqueId, cts.Token);
            if (!IsCurrentDeviceRequest(requestId, generation, deployment, cts)) return;
            foreach (var row in rows) Devices.Add(row);
            var deviceCount = rows.Select(row => row.MachineId).Where(id => id != 0).Distinct().Count();
            DeviceStatusMessage = rows.Count == 0 ? "No failed devices were found for this deployment." :
                $"{rows.Count} failed device records across {deviceCount} {DeviceNoun(deviceCount)}.";
            ExportCsvCommand.NotifyCanExecuteChanged();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception)
        {
            _log.Warning(DeploymentShared.LogArea, "Failed application devices: a read failed.");
            if (!IsCurrentDeviceRequest(requestId, generation, deployment, cts)) return;
            DeviceStatusMessage = DevicesFailed;
        }
        finally
        {
            if (ReferenceEquals(_deviceCts, cts))
            {
                _deviceCts = null;
                if (requestId == _deviceRequestId && generation == _generation) IsLoadingDevices = false;
            }
        }
    }

    private bool CanExportCsv() => Devices.Count > 0 && !IsLoadingDevices;

    private bool IsCurrentDeviceRequest(int requestId, int generation, FailedApplicationDeployment deployment, CancellationTokenSource cts) =>
        requestId == _deviceRequestId && generation == _generation && ReferenceEquals(_deviceCts, cts) &&
        ReferenceEquals(SelectedDeployment, deployment);

    private void CancelDeviceRequest()
    {
        _deviceRequestId++;
        _deviceCts?.Cancel();
        _deviceCts = null;
        Devices.Clear();
        IsLoadingDevices = false;
        ExportCsvCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanExportCsv))]
    private async Task ExportCsvAsync()
    {
        var path = _chooseCsvPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        var generation = _generation;
        var requestId = _deviceRequestId;
        var selectedDeployment = SelectedDeployment;
        var snapshot = Devices.ToList();
        var deviceCount = snapshot.Select(row => row.MachineId).Where(id => id != 0).Distinct().Count();
        try
        {
            var written = await Task.Run(() => _service.ExportCsv(snapshot, path));
            if (!IsCurrentDeviceRequest(requestId, generation, selectedDeployment)) return;
            DeviceStatusMessage = $"Exported {snapshot.Count} failed device records across {deviceCount} {DeviceNoun(deviceCount)} to {written}.";
        }
        catch (Exception)
        {
            // A failed export is logged also when the selection changed while it ran: the file was not saved.
            _log.Warning(DeploymentShared.LogArea, "Failed application devices: CSV export failed.");
            if (!IsCurrentDeviceRequest(requestId, generation, selectedDeployment)) return;
            DeviceStatusMessage = "The failed devices could not be exported.";
        }
    }

    private bool IsCurrentDeviceRequest(int requestId, int generation, FailedApplicationDeployment? deployment) =>
        requestId == _deviceRequestId && generation == _generation && ReferenceEquals(SelectedDeployment, deployment);

    private static string DeviceNoun(int count) => count == 1 ? "device" : "devices";

    public void Release()
    {
        _generation++;
        _listCts?.Cancel();
        CancelDeviceRequest();
        _listCts = null;
        IsLoading = false;
        Deployments.Clear();
        SelectedDeployment = null;
    }
}
