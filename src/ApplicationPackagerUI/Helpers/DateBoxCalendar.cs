using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ContextMenu = System.Windows.Controls.ContextMenu;
using DatePicker = System.Windows.Controls.DatePicker;
using MenuItem = System.Windows.Controls.MenuItem;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The date box of the mock has no calendar button. A double click or the menu of the box opens the calendar; Alt+Down opens it too, as
/// the date box of Windows does.
/// </summary>
public static class DateBoxCalendar
{
    public static readonly DependencyProperty OnDemandProperty = DependencyProperty.RegisterAttached(
        "OnDemand", typeof(bool), typeof(DateBoxCalendar), new PropertyMetadata(false, OnChanged));

    public static bool GetOnDemand(DependencyObject element) => (bool)element.GetValue(OnDemandProperty);

    public static void SetOnDemand(DependencyObject element, bool value) => element.SetValue(OnDemandProperty, value);

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not DatePicker box || e.NewValue is not true) return;
        var open = new MenuItem { Header = "Open calendar", ToolTip = "Opens the calendar to pick a date." };
        // The menu closes before the calendar opens, or the close of the menu would close the calendar again.
        open.Click += (_, _) => OpenLater(box);
        // The menu takes the place of the edit menu of the text box, so it holds the edit commands too.
        var cut = new MenuItem { Command = ApplicationCommands.Cut, ToolTip = "Cuts the selected text to the clipboard." };
        var copy = new MenuItem { Command = ApplicationCommands.Copy, ToolTip = "Copies the selected text to the clipboard." };
        var paste = new MenuItem { Command = ApplicationCommands.Paste, ToolTip = "Pastes the text of the clipboard into the date box." };
        var menu = new ContextMenu { Items = { cut, copy, paste, new System.Windows.Controls.Separator(), open } };
        box.ContextMenu = menu;
        // The text box in the date box has the edit menu of Windows of its own, which would hide the menu of the date box.
        box.Loaded += (_, _) =>
        {
            box.ApplyTemplate();
            if (box.Template?.FindName("PART_TextBox", box) is not FrameworkElement text) return;
            text.ContextMenu = menu;
            cut.CommandTarget = copy.CommandTarget = paste.CommandTarget = text;
        };
        // The calendar opens when the button of the double click is up: the text box takes the mouse while the button is down, and that
        // closes a calendar that is open.
        var twice = false;
        box.PreviewMouseDoubleClick += (_, _) => twice = true;
        box.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((_, _) =>
        {
            if (!twice) return;
            twice = false;
            OpenLater(box);
        }), true);
    }

    private static void OpenLater(DatePicker box) =>
        box.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => box.IsDropDownOpen = true);
}
