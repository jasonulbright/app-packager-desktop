using System.Windows;
using System.Windows.Controls;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The context menu of the control library does not scroll, and a popup that has no room cuts it without telling it, so the entries at the end of a
/// long menu cannot be reached. A long menu takes the drop-down style of the mock, which scrolls, and a height that fits beside its owner.
/// </summary>
public static class LongMenus
{
    private const double Margin = 8, Least = 240;

    private static Style? _style;

    private static Style Scrolling => _style ??= (Style)new ResourceDictionary
    {
        Source = new Uri("/ApplicationPackagerUI;component/Views/Styles/Mock.xaml", UriKind.Relative)
    }["Mk.ContextMenu"];

    /// <summary>Lets <paramref name="menu"/> scroll at no more than <paramref name="height"/>.</summary>
    public static void Scroll(ContextMenu menu, double height)
    {
        menu.Style = Scrolling;
        menu.MaxHeight = height;
    }

    /// <summary>The height of the larger room above or below <paramref name="owner"/> in the work area; a popup takes one of the two.</summary>
    public static double RoomBeside(FrameworkElement owner)
    {
        var area = SystemParameters.WorkArea;
        if (PresentationSource.FromVisual(owner)?.CompositionTarget is not { } target) return Least;
        var top = target.TransformFromDevice.Transform(owner.PointToScreen(new System.Windows.Point(0, 0))).Y;
        return Math.Max(Least, Math.Max(top - area.Top, area.Bottom - top - owner.ActualHeight) - Margin);
    }
}
