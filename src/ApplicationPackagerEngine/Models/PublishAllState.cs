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
        return (true, "Shows the plan, then publishes the selected applications to " + set.Describe() + " after you confirm.", set.ToTargetName());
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
        // The tip names the systems only, so it stays short. The full reasons (PublishActionState.DestinationGate) show in the line under the buttons of the Packages page
        // and in the footer of the Workbench (BlockedLine), in the tooltip of the context strip (ContextStripState) and in the plan of a One Click run (PublishPlan).
        var names = blocked.Select(b => b.Destination).ToList();
        var list = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        return (false, "Needs setup before it publishes. Not ready: " + list + ". Open Settings to set " + (names.Count == 1 ? "it" : "each one") + ".", state.Target);
    }

    /// <summary>
    /// The text that names why Review publish is off: each blocked system with its full reason. The line under the buttons of the Packages page and the footer of the Workbench show it,
    /// because the tip names the systems only. Null when no system in use is blocked.
    /// </summary>
    public static string? BlockedLine(PublishReadiness readiness)
    {
        var state = For(readiness.Systems);
        if (!state.Enabled) return null;
        var blocked = PublishActionState.BlockedDestinations(state.Target, readiness);
        return blocked.Count == 0 ? null : "Review publish is not ready. " + string.Join(" ", blocked.Select(b => b.Destination + ": " + b.Reason));
    }

}
