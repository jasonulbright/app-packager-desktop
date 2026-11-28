using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A key of the keyboard, sent through the input manager to the element that has the focus, from its preview event on, so the keyboard becomes
/// the most recent input device. So tab order, access keys, the menu key and the tooltip of keyboard focus act as for a key that an operator
/// presses.
/// </summary>
internal static class KeyPress
{
    // WPF sets this only for a report of the keyboard driver, which a routed event is not. The tooltip of keyboard focus opens only when it is set.
    private static readonly System.Reflection.MethodInfo MostRecentDevice =
        typeof(InputManager).GetProperty(nameof(InputManager.MostRecentInputDevice))!.GetSetMethod(nonPublic: true)!;

    public static void Press(Key key)
    {
        MostRecentDevice.Invoke(InputManager.Current, [Keyboard.PrimaryDevice]);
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
