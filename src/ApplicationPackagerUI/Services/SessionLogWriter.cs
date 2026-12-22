using System.IO;
using System.Text;
using System.Threading.Channels;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// Writes the lines of the session log on one background task. The thread that logs only queues a line, so it never waits for a file.
/// The task keeps each file open, appends the lines in the order they were queued, and flushes when the queue is empty.
/// <see cref="Flush"/> waits until every line queued before it is on disk; the end of an operation and the exit of the app call it.
/// </summary>
internal sealed class SessionLogWriter
{
    private abstract record Command;

    /// <summary>A new session: the files close, the session file starts with the header, and the rolling file gets the header after its last line.</summary>
    private sealed record Begin(string Directory, string SessionPath, string PersistentPath, string Header) : Command;

    private sealed record Line(string SessionPath, string PersistentPath, string Text) : Command;

    private sealed record FlushMark(TaskCompletionSource Done) : Command;

    private readonly Channel<Command> _queue = Channel.CreateUnbounded<Command>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _gate = new();
    private Task? _task;

    /// <summary>The newest session logs that stay in the folder; older ones are deleted when a session starts.</summary>
    private const int KeptSessionLogs = 30;

    /// <summary>Starts a session log: the files of the earlier session close, and the header is the first line of the new one.</summary>
    public void StartSession(string directory, string sessionPath, string persistentPath, string header) =>
        Post(new Begin(directory, sessionPath, persistentPath, header));

    /// <summary>Queues one line, with its line break, for both files.</summary>
    public void Write(string sessionPath, string persistentPath, string text) => Post(new Line(sessionPath, persistentPath, text));

    /// <summary>Waits until every line queued before this call is written and flushed. False when the wait ended at the limit.</summary>
    public bool Flush(TimeSpan limit)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new FlushMark(done));
        return done.Task.Wait(limit);
    }

    /// <summary>Asks for a flush and returns at once; the task completes when the lines before the request are written.</summary>
    public Task FlushAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new FlushMark(done));
        return done.Task;
    }

    private void Post(Command command)
    {
        lock (_gate) _task ??= Task.Run(RunAsync);
        _queue.Writer.TryWrite(command);
    }

    private async Task RunAsync()
    {
        var files = new Dictionary<string, StreamWriter>(StringComparer.OrdinalIgnoreCase);
        var reader = _queue.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out var command))
            {
                switch (command)
                {
                    case Begin begin:
                        CloseAll(files);
                        Start(begin);
                        break;
                    case Line line:
                        Append(files, line.SessionPath, line.Text);
                        AppendShared(line.PersistentPath, line.Text);
                        break;
                    case FlushMark mark:
                        FlushAll(files);
                        mark.Done.TrySetResult();
                        break;
                }
            }
            // The queue is empty: what was written reaches the disk, so a reader of the file sees the lines at once.
            FlushAll(files);
        }
    }

    private static void Start(Begin begin)
    {
        try
        {
            Directory.CreateDirectory(begin.Directory);
            File.WriteAllText(begin.SessionPath, begin.Header);
            File.AppendAllText(begin.PersistentPath, Environment.NewLine + begin.Header);
            try
            {
                var oldLogs = Directory.GetFiles(begin.Directory, "packr-*.log").OrderByDescending(f => f).Skip(KeptSessionLogs);
                foreach (var old in oldLogs) File.Delete(old);
            }
            catch { }
        }
        catch { }
    }

    private static void Append(Dictionary<string, StreamWriter> files, string path, string text)
    {
        try
        {
            if (!files.TryGetValue(path, out var writer))
            {
                // Another reader and a delete of the file stay possible while the app holds it.
                var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                files[path] = writer = new StreamWriter(stream, new UTF8Encoding(false));
            }
            writer.Write(text);
        }
        catch
        {
            // A line that cannot be written is lost, as it was with the direct write. The next line opens the file again.
            Drop(files, path);
        }
    }

    // The rolling log is shared by every running instance. Each batch opens it, appends and closes it, so no instance writes at a stale position.
    private static void AppendShared(string path, string text)
    {
        try { File.AppendAllText(path, text); }
        catch { }
    }

    private static void FlushAll(Dictionary<string, StreamWriter> files)
    {
        foreach (var path in files.Keys.ToList())
        {
            try { files[path].Flush(); }
            catch { Drop(files, path); }
        }
    }

    private static void CloseAll(Dictionary<string, StreamWriter> files)
    {
        foreach (var path in files.Keys.ToList()) Drop(files, path);
    }

    private static void Drop(Dictionary<string, StreamWriter> files, string path)
    {
        if (!files.Remove(path, out var writer)) return;
        try { writer.Dispose(); } catch { }
    }
}
