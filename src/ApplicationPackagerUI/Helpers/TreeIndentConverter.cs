using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ItemsControl = System.Windows.Controls.ItemsControl;
using TreeViewItem = System.Windows.Controls.TreeViewItem;

namespace ApplicationPackagerUI.Helpers;

/// <summary>The left margin of the content of a tree row: one step for each level above it. The row itself keeps the whole width of the tree.</summary>
public sealed class TreeIndentConverter : IValueConverter
{
    public const double Step = 19;

    public static TreeIndentConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var depth = 0;
        for (var node = value as TreeViewItem; node is not null && ItemsControl.ItemsControlFromItemContainer(node) is TreeViewItem parent; node = parent) depth++;
        return new Thickness(depth * Step, 0, 0, 0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}
