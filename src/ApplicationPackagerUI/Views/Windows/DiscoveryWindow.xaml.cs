using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerUI.Views.Windows;

public partial class DiscoveryWindow
{
    public DiscoveryWindow(DiscoveryDialogViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        // A column is not in the visual tree, so it takes no binding to the view model.
        if (viewModel.ShowStates) colInGrid.Visibility = colInConfigMgr.Visibility = System.Windows.Visibility.Visible;
        viewModel.CloseRequested += (_, _) => Close();
    }
}
