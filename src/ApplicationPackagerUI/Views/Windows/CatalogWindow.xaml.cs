using System.Windows;
using System.Windows.Input;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerUI.Views.Windows;

public partial class CatalogWindow
{
    public CatalogWindow(CatalogViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => Keyboard.Focus(txtCatalogSearch);
    }

    public CatalogViewModel ViewModel => (CatalogViewModel)DataContext;

    private void VendorCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox cb && cb.Tag is VendorGroup group)
        {
            // The click has already toggled IsChecked, so IsChecked holds the new state.
            ViewModel.SetVendor(group, cb.IsChecked == true);
        }
    }

    /// <summary>A click on the application name of a vendor with one application toggles its check box, as a click on the name of an application does.</summary>
    private void SingleRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VendorGroup group })
        {
            ViewModel.SetVendor(group, group.IsAllVisible != true);
            e.Handled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
