using System.Text.Json;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.Discovery;

/// <summary>
/// Which error lines of a site database script hold the timed Site Hygiene refresh (Q-186 review): the lines that say that the account
/// was refused or could not be judged (a failed Windows handshake). A line that says that the database cannot be opened, or that holds no answer
/// about the account (a timeout, a network error), does not.
/// </summary>
public sealed class SiteDatabaseSignInFailureTests
{
    [Theory]
    [InlineData("""{"t":"error","stage":"signin","reason":"logon"}""", true)]
    [InlineData("""{"t":"error","stage":"signin","reason":"sameLogin"}""", true)]
    [InlineData("""{"t":"error","stage":"signin","reason":"other"}""", false)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[18456],"sspi":false,"anonymous":false}""", true)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[18452],"sspi":false,"anonymous":false}""", true)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[18456,18456],"sspi":false}""", true)]
    // The handshake with Windows failed: the cause can be a locked or expired account, and a repeat could count against it.
    [InlineData("""{"t":"error","stage":"sql","numbers":[],"sspi":true,"anonymous":false}""", true)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[18456],"sspi":true,"anonymous":false}""", true)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[4060],"sspi":true,"anonymous":false}""", false)]
    // The login worked and the database cannot be opened.
    [InlineData("""{"t":"error","stage":"sql","numbers":[4060,18456],"sspi":false}""", false)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[911],"sspi":false}""", false)]
    // A timeout, a network error or no number is no answer about the account.
    [InlineData("""{"t":"error","stage":"sql","numbers":[-2],"sspi":false}""", false)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[53],"sspi":false}""", false)]
    [InlineData("""{"t":"error","stage":"sql","numbers":[],"sspi":false}""", false)]
    public void OnlyARefusedAccountHoldsTheTimer(string line, bool holds)
    {
        using var document = JsonDocument.Parse(line);

        Assert.Equal(holds, DiscoveryService.IsSignInFailure(document.RootElement));
    }
}
