namespace ApplicationPackagerUI.Services;

/// <summary>
/// Lets a failure that repeats write one log line, not one for every test. A line is written when the failure differs from the last one that
/// was written (another code, another site), or when <see cref="Interval"/> has passed since that line. A network that flaps does not fill the log.
/// </summary>
public sealed class FailureLogThrottle
{
    /// <summary>How long an identical failure stays out of the log after its line.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    private readonly object _gate = new();
    private string? _key;
    private DateTimeOffset _at;

    /// <summary>True when a line for this failure is to be written now.</summary>
    public bool ShouldWrite(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_key == key && now - _at < Interval) return false;
            (_key, _at) = (key, now);
            return true;
        }
    }
}
