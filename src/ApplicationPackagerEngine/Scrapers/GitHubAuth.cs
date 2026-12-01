using System.Diagnostics;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Resolves a GitHub API token once per process and turns it into a curl
/// configuration fragment for requests to api.github.com.
///
/// Anonymous api.github.com requests share a 60/hour budget per source address,
/// which a full-catalog sweep exhausts. A token raises the budget to 5000/hour.
///
/// Resolution order: the token saved in Settings (an explicit choice of the operator, so it wins), APP_PACKAGER_GITHUB_TOKEN, GITHUB_TOKEN,
/// GH_TOKEN, then `gh auth token`.
/// No token resolves to null and every request stays anonymous.
/// </summary>
public static class GitHubAuth
{
    private const string ApiHost = "api.github.com";

    private static Lazy<(string? Token, string? Source)> Cached = NewCache();

    private static Lazy<(string? Token, string? Source)> NewCache() => new(
        () => ResolveTokenWithSource(Environment.GetEnvironmentVariable, ReadGhCliToken, StoredTokenProvider),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The token that the operator saved in Settings (decrypted for the current Windows user), or null. The application sets it at start.
    /// It comes before the environment variables and the gh CLI: a token that the operator typed overrides what the machine provides.
    /// </summary>
    public static Func<string?>? StoredTokenProvider { get; set; }

    /// <summary>Forgets the resolved token, so the next request resolves again (after a save in Settings).</summary>
    public static void Reset() => Cached = NewCache();

    /// <summary>
    /// The resolved token, or null when none is available. Resolved once per process.
    /// </summary>
    public static string? Token => Cached.Value.Token;

    /// <summary>
    /// Where the token came from: the variable name, "gh auth login", or null
    /// when requests are anonymous.
    /// </summary>
    public static string? TokenSource => Cached.Value.Source;

    /// <summary>
    /// True when the URL targets the GitHub REST API. Release asset downloads live on
    /// other hosts that reject an Authorization header, so only the API host is tokened.
    /// </summary>
    public static bool AppliesTo(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Host.Equals(ApiHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns a curl config body carrying the Authorization header for the URL,
    /// or null when the URL is not a GitHub API call or no token is available.
    /// The header travels over stdin rather than the command line so the token
    /// does not appear in the process arguments.
    /// </summary>
    public static string? CurlConfigFor(string? url)
    {
        if (!AppliesTo(url)) return null;
        // A definition of a vendor feed gets no ambient credential.
        if (ImportedRunScope.Active) return null;
        var token = Token;
        return string.IsNullOrEmpty(token)
            ? null
            : $"header = \"Authorization: Bearer {token}\"\n";
    }

    /// <summary>
    /// Token resolution with injected lookups. Returns the first non-empty of
    /// APP_PACKAGER_GITHUB_TOKEN, GITHUB_TOKEN, or the gh CLI, else null.
    /// </summary>
    public static string? ResolveToken(Func<string, string?> readEnv, Func<string?> readGhCli)
        => ResolveTokenWithSource(readEnv, readGhCli).Token;

    /// <summary>
    /// Token resolution that also names the winning source, for the Settings
    /// status row. A source whose value is refused by Sanitize still ends the
    /// search: the operator set it, so falling through would hide the problem.
    /// </summary>
    public static (string? Token, string? Source) ResolveTokenWithSource(
        Func<string, string?> readEnv, Func<string?> readGhCli, Func<string?>? readStored = null)
    {
        var stored = readStored?.Invoke()?.Trim();
        if (!string.IsNullOrEmpty(stored)) return (Sanitize(stored), "Settings");

        foreach (var name in new[] { "APP_PACKAGER_GITHUB_TOKEN", "GITHUB_TOKEN", "GH_TOKEN" })
        {
            var value = readEnv(name)?.Trim();
            if (!string.IsNullOrEmpty(value)) return (Sanitize(value), name);
        }

        var cli = readGhCli()?.Trim();
        return string.IsNullOrEmpty(cli) ? (null, null) : (Sanitize(cli), "gh auth login");
    }

    /// <summary>
    /// The words that name a token source in every place that shows the GitHub status (the same text as the PowerShell app):
    /// "Token saved in settings", "Environment variable GITHUB_TOKEN", "GitHub CLI sign-in".
    /// </summary>
    public static string SourcePhrase(string? source) => source switch
    {
        null or "" => "No token",
        "Settings" => "Token saved in settings",
        "gh auth login" => "GitHub CLI sign-in",
        _ => "Environment variable " + source
    };

    /// <summary>
    /// A token containing a quote or newline would break out of the curl config
    /// line, so such a value is refused rather than embedded.
    /// </summary>
    private static string? Sanitize(string token)
        => token.AsSpan().IndexOfAny('"', '\r', '\n') >= 0 ? null : token;

    private static string? ReadGhCliToken() =>
        FindGitHubCli(Environment.GetEnvironmentVariable, MachineAndUserPath, File.Exists) is { } gh ? ReadCliToken(gh, "auth token", 10_000) : null;

    /// <summary>
    /// The path of gh.exe, or null. The order is the order of the PowerShell app: the PATH of this process, the machine and user PATH
    /// of the registry, then the folders where the installers of the GitHub CLI put it. A program that a shortcut or a launcher
    /// started can hold a PATH that lacks the folder, because an installer changes the PATH of new sessions only.
    /// </summary>
    internal static string? FindGitHubCli(Func<string, string?> readEnv, Func<IEnumerable<string>> registryPaths, Func<string, bool> exists)
    {
        static IEnumerable<string> Split(string? path) =>
            (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Environment.ExpandEnvironmentVariables);

        IEnumerable<string> Folders()
        {
            foreach (var folder in Split(readEnv("PATH"))) yield return folder;
            foreach (var path in registryPaths())
                foreach (var folder in Split(path)) yield return folder;
            foreach (var (root, below) in new[]
                     {
                         ("ProgramFiles", "GitHub CLI"), ("ProgramFiles(x86)", "GitHub CLI"), ("LOCALAPPDATA", @"Programs\GitHub CLI"),
                         ("LOCALAPPDATA", @"Microsoft\WinGet\Links"), ("USERPROFILE", @"scoop\shims")
                     })
                if (readEnv(root) is { Length: > 0 } value) yield return Path.Combine(value, below);
        }

        // A relative entry would name a program in whatever folder the app was started from.
        return Folders().Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, "gh.exe")).FirstOrDefault(exists);
    }

    private static IEnumerable<string> MachineAndUserPath()
    {
        foreach (var target in new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
        {
            string? value;
            try { value = Environment.GetEnvironmentVariable("Path", target); }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException) { value = null; }
            if (value is not null) yield return value;
        }
    }

    /// <summary>
    /// Runs the CLI and returns its output when it ends with success inside the time limit. The output
    /// is read in the background, so a CLI that hangs cannot hold the caller past the limit.
    /// </summary>
    internal static string? ReadCliToken(string fileName, string arguments, int timeoutMs)
    {
        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            // One deadline covers the wait for the process and the read of its output.
            var clock = Stopwatch.StartNew();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                return null;
            }

            // The process has ended; its pipes close with it. A child that keeps a pipe open is given only
            // the time that is left of the limit.
            var left = TimeSpan.FromMilliseconds(Math.Max(0, timeoutMs - clock.ElapsedMilliseconds));
            if (!stdout.Wait(left) || !stdout.IsCompletedSuccessfully) return null;
            _ = stderr;
            return process.ExitCode == 0 ? stdout.GetAwaiter().GetResult().Trim() : null;
        }
        catch
        {
            // gh CLI absent: anonymous is the documented fallback.
            return null;
        }
    }
}
