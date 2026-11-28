using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A key of the keyboard, sent through the input manager to the element that has the focus, from its preview event on. So tab order, access keys
/// and the menu key act as for a key that an operator presses. WPF opens the tooltip of keyboard focus only for a key of the keyboard driver,
/// which a sent event is not.
/// </summary>
internal static class KeyPress
{
    public static void Press(Key key)
    {
        Send(key, Keyboard.PreviewKeyDownEvent);
        Send(key, Keyboard.PreviewKeyUpEvent);
        StaTestHelper.Flush();
    }

    private static void Send(Key key, RoutedEvent routed)
    {
        var target = (UIElement)Keyboard.FocusedElement;
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = routed });
    }

    /// <summary>Gives <paramref name="from"/> the focus and presses Tab until <paramref name="to"/> has it.</summary>
    public static void TabTo(Window window, UIElement from, UIElement to)
    {
        window.Activate();
        Assert.True(from.Focus(), "The first element did not take the focus.");
        StaTestHelper.Flush();
        for (var i = 0; i < 40 && !ReferenceEquals(Keyboard.FocusedElement, to); i++) Press(Key.Tab);
        Assert.Same(to, Keyboard.FocusedElement);
    }
}
