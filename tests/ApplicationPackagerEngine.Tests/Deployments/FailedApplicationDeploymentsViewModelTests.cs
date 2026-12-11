using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Deployments;
using ApplicationPackagerEngine.Tests.MaintenanceWindows;
using ApplicationPackagerUI.ViewModels.Windows;
using System.ComponentModel;

namespace ApplicationPackagerEngine.Tests.Deployments;

public sealed class FailedApplicationDeploymentsViewModelTests
{
    [Fact]
    public async Task RefreshLoadsTheDeploymentDetailsAndExportUsesTheSelectedRows()
    {
        var service = new FakeFailedApplicationDeploymentService();
        var deployment = new FailedApplicationDeployment(22, "ScopeId_A/Assignment_22", "Tool", "Pilot", "ABC00022", "Required", 1);
        var device = new FailedApplicationDevice("Tool", "Pilot", "ABC00022", 22, "PC01", "CONTOSO\\user", "Install", "General failure", 6,
            2147500037u, "2026-12-09T10:00:00", 22, deployment.AssignmentUniqueId);
        service.Deployments = [deployment];
        service.Devices[deployment.AssignmentUniqueId] = [device, device with { DeploymentType = "Repair" }, device with { MachineId = 23 }];
        var path = Path.Combine(Path.GetTempPath(), "failed-devices.csv");
        var viewModel = new FailedApplicationDeploymentsViewModel(service, new RecordingMaintenanceLog(), () => path);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Same(deployment, viewModel.SelectedDeployment);
        Assert.Equal("PC01", viewModel.Devices[0].MachineName);
        Assert.Equal(3, viewModel.Devices.Count);
        Assert.Equal("3 failed device records across 2 devices.", viewModel.DeviceStatusMessage);
        Assert.Equal(deployment.AssignmentUniqueId, Assert.Single(service.RequestedAssignments));

        await viewModel.ExportCsvCommand.ExecuteAsync(null);

        Assert.Equal(path, service.LastExportPath);
        Assert.Equal(3, service.LastExportRows.Count);
        Assert.Equal("Exported 3 failed device records across 2 devices to " + path + ".", viewModel.DeviceStatusMessage);
    }

    [Fact]
    public async Task IgnoresADeviceReadAfterTheSelectionChangesAwayAndBack()
    {
        var service = new FakeFailedApplicationDeploymentService();
        var first = Deployment(22, "ScopeId_A/Assignment_22", "Tool A");
        var second = Deployment(23, "ScopeId_A/Assignment_23", "Tool B");
        service.Deployments = [first, second];
        var oldFirst = new TaskCompletionSource<IReadOnlyList<FailedApplicationDevice>>();
        var oldSecond = new TaskCompletionSource<IReadOnlyList<FailedApplicationDevice>>();
        var newFirst = new TaskCompletionSource<IReadOnlyList<FailedApplicationDevice>>();
        var current = Device(first, 101, "Fresh", "PC01");
        service.DeviceHandler = (_, _) => service.RequestedAssignments.Count switch
        {
            1 => oldFirst.Task,
            2 => oldSecond.Task,
            3 => newFirst.Task,
            _ => throw new InvalidOperationException("Unexpected device request.")
        };
        var viewModel = CreateViewModel(service);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.SelectedDeployment = second;
        viewModel.SelectedDeployment = first;
        newFirst.SetResult([current, current with { DeploymentType = "Repair" }]);
        await WaitForDeviceStatusAsync(viewModel, "2 failed device records across 1 device.");

        Assert.Equal("2 failed device records across 1 device.", viewModel.DeviceStatusMessage);
        Assert.Equal(new[] { "Fresh", "Repair" }, viewModel.Devices.Select(row => row.DeploymentType));

        oldFirst.SetResult([Device(first, 101, "Stale A", "PC01")]);
        oldSecond.SetResult([Device(second, 202, "Stale B", "PC02")]);
        await Task.Yield();

        Assert.Equal(2, viewModel.Devices.Count);
        Assert.Equal(new[] { "Fresh", "Repair" }, viewModel.Devices.Select(row => row.DeploymentType));
        Assert.Equal("2 failed device records across 1 device.", viewModel.DeviceStatusMessage);
    }

    [Fact]
    public async Task FailedDeploymentRefreshReloadsDetailsForTheStillSelectedDeployment()
    {
        var service = new FakeFailedApplicationDeploymentService();
        var deployment = Deployment(22, "ScopeId_A/Assignment_22", "Tool");
        service.Deployments = [deployment];
        var canceledRead = new TaskCompletionSource<IReadOnlyList<FailedApplicationDevice>>();
        service.DeviceHandler = (_, _) => service.RequestedAssignments.Count switch
        {
            1 => Task.FromResult<IReadOnlyList<FailedApplicationDevice>>([Device(deployment, 101, "Initial", "PC01")]),
            2 => canceledRead.Task,
            3 => Task.FromResult<IReadOnlyList<FailedApplicationDevice>>([Device(deployment, 101, "Recovered", "PC01")]),
            _ => throw new InvalidOperationException("Unexpected device request.")
        };
        var viewModel = CreateViewModel(service);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.SelectedDeployment = null;
        viewModel.SelectedDeployment = deployment;
        service.ListFailure = new InvalidOperationException("List read failed.");
        await viewModel.RefreshCommand.ExecuteAsync(null);
        canceledRead.SetResult([Device(deployment, 101, "Stale", "PC01")]);
        await Task.Yield();

        Assert.Same(deployment, viewModel.SelectedDeployment);
        Assert.Equal(FailedApplicationDeploymentsViewModel.ReadFailed, viewModel.StatusMessage);
        Assert.Equal("Recovered", Assert.Single(viewModel.Devices).DeploymentType);
        Assert.Equal("1 failed device records across 1 device.", viewModel.DeviceStatusMessage);
        Assert.False(viewModel.IsLoadingDevices);
    }

    [Fact]
    public async Task ExportCompletionDoesNotReplaceStatusForANewSelection()
    {
        var service = new FakeFailedApplicationDeploymentService();
        var first = Deployment(22, "ScopeId_A/Assignment_22", "Tool A");
        var second = Deployment(23, "ScopeId_A/Assignment_23", "Tool B");
        service.Deployments = [first, second];
        var exportStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finishExport = new ManualResetEventSlim();
        service.Devices[first.AssignmentUniqueId] = [Device(first, 101, "First", "PC01")];
        service.Devices[second.AssignmentUniqueId] = [Device(second, 202, "Second", "PC02")];
        service.ExportHandler = (_, path) =>
        {
            exportStarted.SetResult();
            finishExport.Wait();
            return path;
        };
        var viewModel = CreateViewModel(service);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        var export = viewModel.ExportCsvCommand.ExecuteAsync(null);
        await exportStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        viewModel.SelectedDeployment = second;
        finishExport.Set();
        await export;

        Assert.Equal("1 failed device records across 1 device.", viewModel.DeviceStatusMessage);
        Assert.Equal("Second", Assert.Single(viewModel.Devices).DeploymentType);
    }

    [Fact]
    public async Task AnExportThatFailsAfterTheSelectionChangesIsLoggedAndKeepsTheNewStatus()
    {
        var service = new FakeFailedApplicationDeploymentService();
        var first = Deployment(22, "ScopeId_A/Assignment_22", "Tool A");
        var second = Deployment(23, "ScopeId_A/Assignment_23", "Tool B");
        service.Deployments = [first, second];
        var exportStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finishExport = new ManualResetEventSlim();
        service.Devices[first.AssignmentUniqueId] = [Device(first, 101, "First", "PC01")];
        service.Devices[second.AssignmentUniqueId] = [Device(second, 202, "Second", "PC02")];
        service.ExportHandler = (_, _) =>
        {
            exportStarted.SetResult();
            finishExport.Wait();
            throw new IOException("disk full");
        };
        var log = new RecordingMaintenanceLog();
        var viewModel = new FailedApplicationDeploymentsViewModel(service, log, () => Path.Combine(Path.GetTempPath(), "failed-devices.csv"));
        await viewModel.RefreshCommand.ExecuteAsync(null);

        var export = viewModel.ExportCsvCommand.ExecuteAsync(null);
        await exportStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        viewModel.SelectedDeployment = second;
        finishExport.Set();
        await export;

        Assert.Contains(log.Entries, entry => entry.Message == "Failed application devices: CSV export failed.");
        Assert.NotEqual("The failed devices could not be exported.", viewModel.DeviceStatusMessage);
    }

    private static FailedApplicationDeploymentsViewModel CreateViewModel(FakeFailedApplicationDeploymentService service) =>
        new(service, new RecordingMaintenanceLog(), () => Path.Combine(Path.GetTempPath(), "failed-devices.csv"));

    private static async Task WaitForDeviceStatusAsync(FailedApplicationDeploymentsViewModel viewModel, string expected)
    {
        if (viewModel.DeviceStatusMessage == expected && !viewModel.IsLoadingDevices) return;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if ((e.PropertyName is nameof(viewModel.DeviceStatusMessage) or nameof(viewModel.IsLoadingDevices)) &&
                viewModel.DeviceStatusMessage == expected && !viewModel.IsLoadingDevices)
                completed.TrySetResult();
        };
        viewModel.PropertyChanged += handler;
        try
        {
            if (viewModel.DeviceStatusMessage == expected && !viewModel.IsLoadingDevices) return;
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            viewModel.PropertyChanged -= handler;
        }
    }

    private static FailedApplicationDeployment Deployment(int id, string uniqueId, string app) =>
        new(id, uniqueId, app, "Pilot", "ABC00022", "Required", 1);

    private static FailedApplicationDevice Device(FailedApplicationDeployment deployment, uint machineId, string deploymentType, string machineName) =>
        new(deployment.Application, deployment.Collection, deployment.CollectionId, machineId, machineName, "CONTOSO\\user", deploymentType,
            "General failure", 6, 2147500037u, "2026-12-09T10:00:00", deployment.AssignmentId, deployment.AssignmentUniqueId);
}
