using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Runs test code on a new STA thread and rethrows its failure on the calling thread.</summary>
internal static class StaTestHelper
{
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>Runs every queued dispatcher operation down to the idle priority.</summary>
    public static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>The limit of <see cref="PumpUntil"/> when a call names none. It is long because it must hold for every wait of the suite, also for a slow step.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The limit for a wait on a state that a test double sets: a task of a command that ends, a view model that leaves its busy state, a list that a fake
    /// service fills. Nothing reads a disk, a network or a child process. The state needs a continuation on the thread pool and then the dispatcher of the test.
    /// A limit of 10 seconds failed for such a wait in full runs on the lab client (the thread pool was busy), so this limit is three times that.
    /// </summary>
    public static readonly TimeSpan FakeStateWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The limit for a wait on a state that only the dispatcher of the test thread sets: a click that arrives, a window that becomes active. No thread-pool
    /// thread takes part. The other waits of the suite of this kind (a focus that moves, a menu that opens) use 10 to 15 seconds.
    /// </summary>
    public static readonly TimeSpan DispatcherStateWait = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Runs dispatcher operations until the condition holds; throws after the timeout. A test returns as soon as the condition holds, so the limit costs time
    /// only when the condition never holds: a hang shows after the limit and not before. Without <paramref name="timeout"/> the limit is
    /// <see cref="DefaultWait"/>. A call that knows what it waits for names a shorter limit: <see cref="FakeStateWait"/> or <see cref="DispatcherStateWait"/>,
    /// or a limit of its own. Choose the limit from the state that the test waits for, not from the time that a run on a slow computer took.
    /// </summary>
    public static void PumpUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultWait;
        var deadline = DateTime.UtcNow + limit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"The condition did not hold within {limit.TotalSeconds:0} seconds.");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        Flush();
    }
}
