namespace ApplicationPackagerEngine.Models;

/// <summary>
/// A refusal whose reason the app wrote itself (a fixed sentence, no system or server text inside). The log shows its message as it is
/// (<see cref="SiteQueryFailure.RefusalLine"/>); every other exception shows only <see cref="SiteQueryFailure.SafeFailureLine"/>.
/// </summary>
public sealed class AppRefusalException(string message) : InvalidOperationException(message);
