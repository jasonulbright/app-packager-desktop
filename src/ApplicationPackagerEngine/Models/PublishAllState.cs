namespace ApplicationPackagerEngine.Models;

/// <summary>
/// The Review publish button: it publishes to every system that Settings, Systems in Use turns on, in one run. It is off when no system is on.
/// </summary>
public static class PublishAllState
{
    /// <summary>The state of the button, its tooltip, and the publish target that one run uses.</summary>
    public static (bool Enabled, string ToolTip, string Target) For(SystemsInUse? systems)
    {
        var set = new DestinationSet(systems?.ConfigMgr ?? false, systems?.Wsus ?? false, systems?.Intune ?? false);
        if (!set.ConfigMgr && !set.Wsus && !set.Intune)
            return (false, "Needs setup before it publishes. No system is in use: turn on ConfigMgr, Intune or WSUS in Settings, Systems in Use.", "");
        return (true, "Shows the plan to publish the checked applications to " + set.Describe() + " in one run.", set.ToTargetName());
    }

    /// <summary>
    /// The state with readiness: a system that is in use and not ready blocks the button, and the tooltip names
    /// each blocked system with its reason. The run never publishes to a smaller set than Settings names.
    /// </summary>
    public static (bool Enabled, string ToolTip, string Target) For(PublishReadiness readiness)
    {
        var state = For(readiness.Systems);
        if (!state.Enabled) return state;
        var blocked = PublishActionState.BlockedDestinations(state.Target, readiness);
        if (blocked.Count == 0) return state;
        return (false, "Needs setup before it publishes. " + string.Join(" ", blocked.Select(b => b.Destination + ": " + b.Reason)), state.Target);
    }

}
