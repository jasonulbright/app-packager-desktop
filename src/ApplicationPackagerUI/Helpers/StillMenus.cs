using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// Keeps the pointer off a context menu while the menu slides into its place. The control library slides a menu down from above its place. The
/// menu of a button then passes under the pointer, which rests on the button, and Windows reads that as a pointer on an item: the tool tip of
/// that item opens and covers the first item of the menu. Keys reach the menu during the slide.
/// </summary>
public static class StillMenus
{
    /// <summary>A little longer than the slide of the control library.</summary>
    public static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(250);

    private static bool _registered;

    /// <summary>Registers the class handler once; every context menu that opens after this call follows the rule.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnOpened));
    }

    private static void OnOpened(object sender, RoutedEventArgs e)
    {
        // The part that slides is the root of the template. The menu itself stays hit-testable: it holds the mouse capture that keeps it open.
        if (sender is not ContextMenu menu || VisualTreeHelper.GetChildrenCount(menu) == 0 || VisualTreeHelper.GetChild(menu, 0) is not UIElement sliding) return;
        sliding.IsHitTestVisible = false;
        var timer = new DispatcherTimer(DispatcherPriority.Normal, menu.Dispatcher) { Interval = SlideTime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            sliding.ClearValue(UIElement.IsHitTestVisibleProperty);
        };
        timer.Start();
    }
}
