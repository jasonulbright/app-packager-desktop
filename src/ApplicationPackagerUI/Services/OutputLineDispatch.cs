namespace ApplicationPackagerUI.Services;

/// <summary>
/// Delivers a run's output line to its sink: through the WPF dispatcher when an
/// application object exists, else on the calling thread. A process that never
/// creates a System.Windows.Application has no dispatcher to post to.
/// </summary>
public static class OutputLineDispatch
{
    public static void Post(Action<string>? sink, string line)
    {
        if (sink is null) return;
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher) dispatcher.InvokeAsync(() => sink(line));
        else sink(line);
    }

    /// <summary>
    /// A sink that is safe to call from any thread. A call from the thread that made the sink reaches <paramref name="sink"/> at once.
    /// A call from another thread, such as engine work off the dispatcher, is posted in order to the dispatcher of the thread that made the sink.
    /// A thread with no dispatcher gets the sink back as it is. Call it on the dispatcher thread, before the work that reports starts.
    /// </summary>
    public static Action<string>? OnDispatcher(Action<string>? sink)
    {
        if (sink is null) return null;
        if (System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) is not { } dispatcher) return sink;
        return line =>
        {
            if (dispatcher.CheckAccess()) sink(line);
            else dispatcher.InvokeAsync(() => sink(line));
        };
    }

    public static async Task SendAsync(Action<string>? sink, string line)
    {
        if (sink is null) return;
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher) await dispatcher.InvokeAsync(() => sink(line));
        else sink(line);
    }
}
