using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Services.VendorImport;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>A version lookup that failed. The message is one ASCII line that names the facts of the request.</summary>
public sealed class FetchFailedException(string message) : InvalidOperationException(message);

/// <summary>
/// The text of a failed version lookup. A site that sits behind a proxy, a filter or a cache fails in ways that look alike
/// ("no version"), so the text names what curl and the server said: the status, the host, the proxy, the curl exit code and
/// its meaning, the content type, the start of an answer that is not JSON, and the GitHub rate limit.
/// </summary>
public static partial class FetchFailure
{
    private const int PreviewLength = 120;

    [GeneratedRegex(@"(?<=://|')[^'\s]*@")]
    private static partial Regex SignInPart();

    [GeneratedRegex(@"^HTTP/\S+\s+(?<status>\d{3})(?:\s+(?<reason>[^\r\n]*))?", RegexOptions.Multiline)]
    private static partial Regex StatusLine();

    /// <summary>What one curl run produced.</summary>
    public sealed record Response(string Url, int ExitCode, string StdErr, string HeaderText, string? Body, string Proxy);

    /// <summary>The status code of the last response in a curl -D file, or null when no response arrived.</summary>
    public static int? StatusOf(string headerText)
    {
        var block = LastBlock(headerText);
        if (block.Count == 0) return null;
        var match = StatusLine().Match(block[0]);
        return match.Success ? int.Parse(match.Groups["status"].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>True for a status that is a finished answer to a GET: 200 to 299.</summary>
    public static bool IsSuccess(int? status) => status is >= 200 and <= 299;

    /// <summary>The failure text of a run, or null when curl ended with exit 0, the answer is 2xx and the body is not empty.</summary>
    public static string? FailureOf(Response response)
    {
        var status = StatusOf(response.HeaderText);
        var empty = string.IsNullOrWhiteSpace(response.Body);
        if (response.ExitCode == 0 && (status is null || IsSuccess(status)) && !empty) return null;
        return Describe(response, empty && response.ExitCode == 0 && IsSuccess(status));
    }

    /// <summary>One ASCII line with the sentence and the facts of a failed request.</summary>
    public static string Describe(Response response, bool emptyAnswer = false)
    {
        var block = LastBlock(response.HeaderText);
        var status = StatusOf(response.HeaderText);
        var reason = block.Count > 0 && StatusLine().Match(block[0]) is { Success: true } m ? m.Groups["reason"].Value.Trim() : "";
        var headers = HeadersOf(block);
        headers.TryGetValue("content-type", out var contentType);
        headers.TryGetValue("x-ratelimit-remaining", out var remaining);
        var host = Uri.TryCreate(response.Url, UriKind.Absolute, out var uri) ? uri.Host : "the host";

        var sentence = response.ExitCode != 0
            ? TunnelRefusal(response.StdErr, status) ?? CurlSentence(response.ExitCode)
            : emptyAnswer ? "The server answered with an empty body."
            : StatusSentence(status);

        var facts = new List<string>
        {
            $"host {host}",
            status is { } s ? $"HTTP {s}{(reason.Length > 0 ? " " + reason : "")}" : "no HTTP answer",
            response.Proxy.Length > 0 ? response.Proxy : "no proxy",
            $"curl exit {response.ExitCode}"
        };
        if (OneLine(response.StdErr, PreviewLength) is { Length: > 0 } said) facts.Add($"curl said \"{said}\"");
        if (!string.IsNullOrWhiteSpace(contentType)) facts.Add($"content type {OneLine(contentType, 60)}");
        if (!IsJson(contentType, response.Body) && OneLine(response.Body, PreviewLength) is { Length: > 0 } start)
            facts.Add($"the answer starts \"{start}\"");
        if (!string.IsNullOrWhiteSpace(remaining)) facts.Add($"x-ratelimit-remaining {OneLine(remaining, 12)}");

        return OneLine($"{sentence} {string.Join("; ", facts)}.", 600, keepQuotes: true);
    }

    /// <summary>The plain sentence for a curl exit code.</summary>
    public static string CurlSentence(int exitCode) => exitCode switch
    {
        3 => "The address is malformed (curl: URL malformed).",
        5 => "The proxy name could not be resolved (curl: could not resolve proxy).",
        6 => "The host name could not be resolved (curl: could not resolve host).",
        7 => "The connection to the server or the proxy failed (curl: could not connect).",
        28 => "The request timed out (curl: operation timed out).",
        35 => "The TLS handshake failed (curl: TLS connect error).",
        56 => "The connection was refused or reset, or the proxy refused the tunnel (curl: receive failure).",
        60 => "The certificate is not trusted (curl: peer certificate cannot be authenticated).",
        _ => $"curl could not finish the request (curl exit {exitCode.ToString(CultureInfo.InvariantCulture)})."
    };

    /// <summary>The sentence for a proxy that answers the CONNECT request of curl with an error status, or null for any other failure.</summary>
    private static string? TunnelRefusal(string stdErr, int? status) =>
        status is { } code && !IsSuccess(code) && stdErr.Contains("CONNECT tunnel failed", StringComparison.OrdinalIgnoreCase)
            ? code == 407 ? StatusSentence(code) : $"The proxy refused the connection to the server (HTTP {code})."
            : null;

    private static string StatusSentence(int? status) => status switch
    {
        304 => "A cache answered 304 Not Modified instead of the data.",
        401 => "The server asks for a sign-in (HTTP 401).",
        403 => "The request was refused (HTTP 403).",
        404 => "The address was not found (HTTP 404).",
        407 => "The proxy asks for a sign-in (HTTP 407).",
        429 => "The server limits the requests (HTTP 429).",
        >= 500 => $"The server reports an error (HTTP {status}).",
        { } other => $"The server answered HTTP {other}.",
        _ => "No answer arrived."
    };

    /// <summary>The proxy that a curl run used: host:port without credentials, or an empty string for none.</summary>
    public static string ProxyUsed(IReadOnlyList<string> curlArguments, string url)
    {
        for (var i = 0; i < curlArguments.Count; i++)
        {
            if (curlArguments[i] == "--noproxy") return "";
            if (curlArguments[i] is "--proxy" or "-x" && i + 1 < curlArguments.Count)
                return "proxy " + HostPort(curlArguments[i + 1]);
        }
        if (!WindowsProxy.UserChoseProxy()) return "";
        var secure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        string[] names = secure ? ["HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy"] : ["HTTP_PROXY", "http_proxy", "ALL_PROXY", "all_proxy"];
        foreach (var name in names)
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
                return $"proxy {HostPort(value)} (from {name})";
        return "a proxy from a curl config file";
    }

    /// <summary>host:port of a proxy address, with no sign-in part.</summary>
    public static string HostPort(string proxy)
    {
        var scheme = proxy.IndexOf("://", StringComparison.Ordinal);
        var rest = scheme >= 0 ? proxy[(scheme + 3)..] : proxy;
        // Everything up to the last '@' is the sign-in part. It goes before the address is parsed: a password that starts with digits and
        // a '/' would otherwise read as the host and the port, with the user name as the host.
        var at = rest.LastIndexOf('@');
        if (at >= 0) rest = rest[(at + 1)..];
        var text = (scheme >= 0 ? proxy[..(scheme + 3)] : "http://") + rest;
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        return OneLine(rest, 60);
    }

    /// <summary>True when the content type says JSON or the body starts like JSON.</summary>
    public static bool IsJson(string? contentType, string? body)
    {
        if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true) return true;
        var first = body?.TrimStart().FirstOrDefault();
        return first is '{' or '[';
    }

    /// <summary>The text on one line: redacted of secrets, control characters and white space collapsed, ASCII only, cut to the length. A double quote becomes a single quote unless <paramref name="keepQuotes"/> is set.</summary>
    public static string OneLine(string? text, int length, bool keepQuotes = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        // The sign-in part of an address goes first: a password can hold '/' or '?', which the later steps read as the path or the query.
        var safe = SecretRedactor.Redact(SecretRedactor.WithoutQueries(SignInPart().Replace(text, "***@")));
        var builder = new StringBuilder();
        var space = false;
        foreach (var c in safe)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { space = builder.Length > 0; continue; }
            if (space) { builder.Append(' '); space = false; }
            builder.Append(c < 127 ? c : '?');
            if (builder.Length >= length) break;
        }
        return keepQuotes ? builder.ToString() : builder.ToString().Replace('"', '\'');
    }

    private static Dictionary<string, string> HeadersOf(List<string> block)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in block.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    /// <summary>The lines of the last header block of a curl -D file: the final answer after redirects and proxy tunnels.</summary>
    private static List<string> LastBlock(string headerText)
    {
        var lines = (headerText ?? "").Replace("\r\n", "\n").Split('\n');
        var start = -1;
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].StartsWith("HTTP/", StringComparison.Ordinal)) start = i;
        if (start < 0) return [];
        var block = new List<string>();
        for (var i = start; i < lines.Length && lines[i].Length > 0; i++) block.Add(lines[i]);
        return block;
    }
}
