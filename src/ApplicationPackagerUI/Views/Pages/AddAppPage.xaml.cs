using System.Windows;
using System.Windows.Controls.Primitives;
using ContextMenu = System.Windows.Controls.ContextMenu;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerUI.Views.Pages;

/// <summary>Add from web: the wizard that adds an application with a remote version source.</summary>
public partial class AddAppPage
{
    public AddAppPage(AddAppViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        // The detection editor and the result panel are shared with other pages; on this page they take the styles of the mock.
        Helpers.MockControlStyles.Apply(DetectionEditor, this);
        Helpers.MockControlStyles.Apply(ResultPanel, this);
        SaveSplit.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(SaveArrow_Click));
    }

    // The control library opens the menu of the arrow only when the mouse is released on it. A key press on the arrow raises its click, which
    // opens the menu here.
    private void SaveArrow_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not ToggleButton || SaveSplit.Flyout is not ContextMenu menu) return;
        menu.MinWidth = SaveSplit.ActualWidth;
        menu.PlacementTarget = SaveSplit;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void SaveAndOpenWorkbench_Click(object sender, RoutedEventArgs e) =>
        ((AddAppViewModel)DataContext).SaveAndOpenWorkbenchCommand.Execute(null);
}
