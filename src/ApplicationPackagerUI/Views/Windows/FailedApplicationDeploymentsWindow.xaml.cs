using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Logging;
using ApplicationPackagerUI.ViewModels.Windows;
using Microsoft.Win32;

namespace ApplicationPackagerUI.Views.Windows;

public partial class FailedApplicationDeploymentsWindow
{
    private readonly FailedApplicationDeploymentsViewModel _viewModel;

    public FailedApplicationDeploymentsWindow(IFailedApplicationDeploymentService service, IAppLog log)
    {
        _viewModel = new FailedApplicationDeploymentsViewModel(service, log, PickCsvPath);
        DataContext = _viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await _viewModel.RefreshCommand.ExecuteAsync(null);
        Closed += (_, _) => _viewModel.Release();
    }

    private string? PickCsvPath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Failed Devices",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = "failed-devices.csv",
            OverwritePrompt = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
