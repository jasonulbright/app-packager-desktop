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
    private static readonly State Shared = new();

    /// <summary>Which of the two overrides ran. A test holds its own copy, so it does not change the one of the process.</summary>
    internal sealed class State
    {
        public bool FrameworkDone;
        public bool ContentDone;
    }

    /// <summary>
    /// Makes the tip of a disabled control show. Call it before the first window opens; a second call does nothing. Each type has its own flag, because OverrideMetadata
    /// throws when it runs twice for one type: a call after a failure then does only the part that is missing, and the exception shows again if the part fails again.
    /// </summary>
    public static void Register() =>
        Register(type => ToolTipService.ShowOnDisabledProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(true)), Shared);

    /// <summary>The work of Register with the override and the flags as parameters, so a test can make the first call fail and check the second.</summary>
    internal static void Register(Action<Type> overrideDefault, State state)
    {
        lock (Gate)
        {
            if (!state.FrameworkDone)
            {
                overrideDefault(typeof(FrameworkElement));
                state.FrameworkDone = true;
            }
            if (!state.ContentDone)
            {
                // A Hyperlink and a Run are content elements, not framework elements: the default above does not reach them.
                overrideDefault(typeof(FrameworkContentElement));
                state.ContentDone = true;
            }
        }
    }
}
