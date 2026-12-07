using System.Diagnostics;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// What makes two connection failures the same one for the log: the site (code and host), the stable code of the failure and the type of the
/// exception. The page and the reconnector build their keys here, so one failure has one key in both.
/// </summary>
public readonly record struct FailureKey(string Site, string Code, string ExceptionType)
{
    /// <summary>The key of a failure. The code is read from the reason, or, when there is none, from the message of the exception; only the code is kept.</summary>
    public static FailureKey Of(string? siteCode, string? host, string? reason, Exception? exception) => new(
        SiteIdentity.Key(siteCode, host),
        SiteQueryFailure.Code(string.IsNullOrWhiteSpace(reason) && exception is not null ? exception.Message : reason),
        exception?.GetType().Name ?? "");
}

/// <summary>
/// Lets a failure that repeats write one log line, not one for every test. Every failure (<see cref="FailureKey"/>) has its own slot, so two
/// codes that alternate do not write a line each time. A line is written for a failure that has none inside <see cref="Interval"/>, and for a failure
/// that returns after the site answered (<see cref="Succeeded"/>): that is a new outage. The time is monotonic, so a change of the clock of the
/// computer neither hides a line nor writes one too early. The slots are few: when all are used, the oldest one goes.
/// </summary>
public sealed class FailureLogThrottle
{
    /// <summary>How long an identical failure stays out of the log after its line.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    /// <summary>The most failures that are remembered at once.</summary>
    public const int Slots = 16;

    private static readonly long Origin = Stopwatch.GetTimestamp();

    private readonly object _gate = new();
    private readonly Dictionary<FailureKey, TimeSpan> _written = [];
    private readonly Func<TimeSpan> _clock;

    /// <param name="clock">A monotonic time; a test replaces it. The time since an arbitrary start of the process, never the time of day.</param>
    public FailureLogThrottle(Func<TimeSpan>? clock = null) => _clock = clock ?? (() => Stopwatch.GetElapsedTime(Origin));

    /// <summary>
    /// A throttle that resets with the state: each time the state becomes Connected, by any route (<see cref="SiteStateService.ConfigMgrConnected"/>),
    /// the failures of the site that answered are forgotten, so the next failure of it writes its line. This is the one place of the reset.
    /// </summary>
    /// <param name="state">The shared state of the strip.</param>
    /// <param name="clock">A monotonic time; a test replaces it.</param>
    public FailureLogThrottle(SiteStateService state, Func<TimeSpan>? clock = null) : this(clock) =>
        state.ConfigMgrConnected += () => Succeeded(state.Current.SiteCode, state.Current.Host);

    /// <summary>True when a line for this failure is to be written now.</summary>
    public bool ShouldWrite(FailureKey key)
    {
        lock (_gate)
        {
            var now = _clock();
            // A time that went backwards (a clock that a test turns back) is not inside the interval: the slot is old then.
            if (_written.TryGetValue(key, out var at) && now >= at && now - at < Interval) return false;
            if (!_written.ContainsKey(key) && _written.Count >= Slots)
            {
                var oldest = _written.MinBy(pair => pair.Value).Key;
                _written.Remove(oldest);
            }
            _written[key] = now;
            return true;
        }
    }

    /// <summary>The site answered: its failures are over. The next failure of that site writes a line again. Called by the state only (see the constructor).</summary>
    internal void Succeeded(string? siteCode, string? host)
    {
        var site = SiteIdentity.Key(siteCode, host);
        lock (_gate)
        {
            foreach (var key in _written.Keys.Where(k => k.Site == site).ToList()) _written.Remove(key);
        }
    }
}
