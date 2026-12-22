using System.Reflection;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Services.Logging;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// An error that no part of the app handled. The log gets all of it, with the stack trace. The box gets the reason in plain words and the
/// name of the log file, never the trace.
/// </summary>
public static class UnhandledError
{
    public const string LogArea = "App";

    /// <summary>Writes the error to the log and returns the text of the box.</summary>
    public static string Report(Exception ex, IAppLog log)
    {
        log.Write(AppLogLevel.Error, LogArea, "Unhandled error. " + SecretMask.Apply(ex.ToString()));
        return Text(ex, log.SessionFile);
    }

    /// <summary>
    /// Writes an error that came outside the dispatcher (a pool thread, or a task that nobody awaited) to the log. No box opens: the thread has
    /// no window, and the process can end at once.
    /// </summary>
    public static void ReportToLog(object? error, string source, IAppLog log)
    {
        var text = error is Exception ex ? ex.ToString() : $"An object of type {error?.GetType().Name ?? "none"} was thrown.";
        log.Write(AppLogLevel.Error, LogArea, $"Unhandled error ({source}). " + SecretMask.Apply(text));
    }

    /// <summary>True when the app cannot go on after an error on the dispatcher: the host was not built, or no window opened.</summary>
    public static bool EndsTheApp(bool hostBuilt, bool windowOpened) => !hostBuilt || !windowOpened;

    public static string Text(Exception ex, string? logFile)
    {
        var where = string.IsNullOrWhiteSpace(logFile) ? "The log could not be written." : "The log has the details: " + logFile;
        return $"The action did not finish.{Environment.NewLine}{Environment.NewLine}{Reason(ex)}{Environment.NewLine}{Environment.NewLine}{where}";
    }

    /// <summary>The message of the error. A wrapper that says only that something inside failed gives way to what is inside it.</summary>
    private static string Reason(Exception ex)
    {
        while (ex is TargetInvocationException or AggregateException or TypeInitializationException && ex.InnerException is { } inner) ex = inner;
        var message = SecretMask.Apply(ex.Message ?? "").Trim();
        return message.Length > 0 ? message : "No reason was given.";
    }
}
