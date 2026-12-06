using System.Windows;
using System.Windows.Controls;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The defaults of every tip in the app. WPF shows the tip of a disabled control only when ToolTipService.ShowOnDisabled is true, and the
/// default is false. A control that is off, for example while a run is active, would give no reason when the user hovers it. This class sets
/// the default to true for every control and every content element (Hyperlink), once. A second call does nothing, so the order of the tests and the number of calls do not matter.
/// </summary>
public static class TipDefaults
{
    private static readonly object Gate = new();
    private static bool _registered;

    /// <summary>Makes the tip of a disabled control show. Call it before the first window opens; a second call does nothing.</summary>
    public static void Register()
    {
        // The lock makes a second thread wait until the overrides are in place. The flag is set after them, so a failed override can be tried again
        // and no caller sees "registered" while the defaults are still missing. OverrideMetadata throws when it is called twice for one type.
        lock (Gate)
        {
            if (_registered) return;
            ToolTipService.ShowOnDisabledProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(true));
            // A Hyperlink and a Run are content elements, not framework elements: the default above does not reach them.
            ToolTipService.ShowOnDisabledProperty.OverrideMetadata(typeof(FrameworkContentElement), new FrameworkPropertyMetadata(true));
            _registered = true;
        }
    }
}
