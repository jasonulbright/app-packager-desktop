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

    private static volatile bool _forced;

    /// <summary>True after the app asked for a shutdown that a window cannot refuse (an update that installs and closes the app).</summary>
    public static bool ShutdownForced => _forced;

    /// <summary>Ends the app as <see cref="System.Windows.Application.Shutdown()"/> does, and tells the close guard that a refusal has no effect.</summary>
    public static void ForceShutdown()
    {
        _forced = true;
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>True when the window may close. With no run, nothing is asked.</summary>
    public static bool MayClose(bool runInProgress, Func<string, string, bool> ask) => MayClose(runInProgress, ShutdownForced, ask);

    /// <summary>
    /// True when the window may close. A shutdown that cannot be refused asks nothing: the answer would change nothing, and the run must stop
    /// the same way.
    /// </summary>
    public static bool MayClose(bool runInProgress, bool shutdownForced, Func<string, string, bool> ask) =>
        !runInProgress || shutdownForced || ask(Title, Message);
}
