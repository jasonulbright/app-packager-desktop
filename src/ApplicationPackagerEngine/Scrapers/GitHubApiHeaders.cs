using System.Reflection;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// The request headers for api.github.com: the program names itself, asks for the GitHub JSON media type and API version, and asks every
/// cache between the computer and GitHub for a fresh answer. A caching proxy would otherwise serve an old release list. Other hosts keep
/// the headers of their definition.
/// </summary>
public static class GitHubApiHeaders
{
    /// <summary>The version in the User-Agent. Tests replace it.</summary>
    internal static Func<string> Version { get; set; } = ProgramVersion;

    public static string UserAgent => "AppPackagerDesktop/" + Version();

    /// <summary>The headers that go to api.github.com unless the definition names the same header itself.</summary>
    public static IReadOnlyList<(string Name, string Value)> Defaults { get; } =
    [
        ("Accept", "application/vnd.github+json"),
        ("X-GitHub-Api-Version", "2022-11-28"),
        ("Cache-Control", "no-cache"),
        ("Pragma", "no-cache")
    ];

    /// <summary>
    /// The curl options with the GitHub headers: a -A option is replaced by the honest User-Agent, and each default header is added
    /// when the options carry no header of that name. A User-Agent given with -H stays.
    /// </summary>
    public static List<string> Apply(IReadOnlyList<string> options)
    {
        var result = new List<string>();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i] is "-A" or "--user-agent" && i + 1 < options.Count) { i++; continue; }
            if (options[i] is "-H" or "--header" && i + 1 < options.Count)
            {
                var colon = options[i + 1].IndexOf(':');
                if (colon > 0) named.Add(options[i + 1][..colon].Trim());
            }
            result.Add(options[i]);
        }
        if (!named.Contains("User-Agent")) { result.Add("-A"); result.Add(UserAgent); }
        foreach (var (name, value) in Defaults)
        {
            if (named.Contains(name)) continue;
            result.Add("-H");
            result.Add($"{name}: {value}");
        }
        return result;
    }

    private static string ProgramVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(GitHubApiHeaders).Assembly;
        var text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var plus = text.IndexOf('+');
        return plus > 0 ? text[..plus] : text;
    }
}
