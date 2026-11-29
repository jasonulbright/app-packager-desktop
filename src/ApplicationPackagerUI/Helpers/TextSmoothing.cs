using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MenuItem = System.Windows.Controls.MenuItem;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The subpixel (ClearType) text smoothing of the pop-ups: menus, drop-down lists and tool tips. Each is a layered window with a
/// transparent surface, where WPF draws gray text. RenderOptions.ClearTypeHint says that the surface behind the text is opaque. A layer, such
/// as the shadow or the clip of the pop-up, needs the hint below it, so the hint goes to each item and to the content of a tool tip. The hint
/// sets no smoothing: the settings of Windows still decide. The windows of the app need no hint: <see cref="OpaqueWindowSurface"/> keeps
/// their surface opaque. The items of a drop-down list get the hint from their styles (Views/Styles/DropDowns.xaml and Mock.xaml).
/// </summary>
public static class TextSmoothing
{
    private static bool _registered;

    /// <summary>Registers the class handlers once; every pop-up that opens after this call gets the hint.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnMenu));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler(OnSubmenu));

        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnToolTip));
    }

    private static void OnMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        Hint(menu);
        HintItems(menu);
    }

    private static void OnSubmenu(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item) HintItems(item);
    }

    // An item that is an element is its own container and takes the hint at once. The containers of other items exist after the layout.
    private static void HintItems(ItemsControl menu)
    {
        foreach (var element in menu.Items.OfType<UIElement>()) Hint(element);
        menu.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            for (var i = 0; i < menu.Items.Count; i++)
                if (menu.ItemContainerGenerator.ContainerFromIndex(i) is { } container)
                {
                    Hint(container);
                    Fill(container);
                }
        });
    }

    // WPF needs an opaque background close behind the text. The root of an item template is clear, so it takes the color of the surface of
    // the menu behind it, which looks the same.
    private static void Fill(DependencyObject item)
    {
        if (VisualTreeHelper.GetChildrenCount(item) == 0 || VisualTreeHelper.GetChild(item, 0) is not Border root) return;
        if (root.Background is not (null or SolidColorBrush { Color.A: 0 })) return;
        for (var parent = VisualTreeHelper.GetParent(item); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is Border { Background: SolidColorBrush { Color.A: 255 } surface })
            {
                root.Background = surface;
                return;
            }
    }

    private static void OnToolTip(object sender, RoutedEventArgs e)
    {
        if (sender is not ToolTip tip) return;
        Hint(tip);
        tip.ApplyTemplate();
        HintPresenters(tip);
    }

    private static void HintPresenters(DependencyObject element)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is ContentPresenter) Hint(child);
            else HintPresenters(child);
        }
    }

    private static void Hint(DependencyObject element) => RenderOptions.SetClearTypeHint(element, ClearTypeHint.Enabled);
}
