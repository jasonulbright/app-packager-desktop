namespace ApplicationPackagerUI.Services;

/// <summary>
/// The question that the main window asks when it closes during a run. Closing stops the run and ends its child processes, so a publish can stop
/// in the middle of a step. The window closes only after the operator answers Yes.
/// </summary>
public static class RunCloseGuard
{
    public const string Title = "Close While Running";

    public const string Message =
        "A run is in progress. If you close now, the run stops, and a publish can stay unfinished.\n\nDo you want to close anyway?";

    /// <summary>True when the window may close. With no run, nothing is asked.</summary>
    public static bool MayClose(bool runInProgress, Func<string, string, bool> ask) => !runInProgress || ask(Title, Message);
}
