namespace ApplicationPackagerUI.Services;

/// <summary>Stub of stage A of Q-223: no behavior yet.</summary>
public sealed class ConfigMgrReconnector : IDisposable
{
    public ConfigMgrReconnector(SiteStateService state, Func<Task> runTest, Func<DateTimeOffset>? clock = null) { }
    public static TimeSpan DelayAfter(int failures) => TimeSpan.Zero;
    public bool IsTesting => false;
    public DateTimeOffset? NextAttempt => null;
    public Task TestNowAsync() => Task.CompletedTask;
    public Task? Tick() => null;
    public Task? Nudge() => null;
    public void Start() { }
    public void Dispose() { }
}
