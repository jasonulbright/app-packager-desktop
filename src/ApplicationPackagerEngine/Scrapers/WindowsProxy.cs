namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Gives curl.exe the proxy that Windows is set to use for an address, a proxy script included. curl takes a proxy from its options, its
/// config file and the proxy environment variables. When the user gave it none of these, the request gets the address of the Windows
/// proxy. No Windows sign-in goes to the proxy, because any proxy that Windows finds on a network could ask for it.
/// </summary>
public static class WindowsProxy
{
    private static readonly string[] Variables = ["HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY"];

    /// <summary>Whether requests go to the Windows proxy. The application sets it from the setting of the user; the default is on. With it off, curl runs without the Windows proxy.</summary>
    public static Func<bool> Enabled { get; set; } = () => true;

    /// <summary>The proxy that Windows uses for an address, or null for a direct connection. Tests replace it.</summary>
    internal static Func<Uri, Uri?> Resolve { get; set; } = SystemProxy;

    /// <summary>True when an environment variable or a curl config file of the user names a proxy. Tests replace it.</summary>
    internal static Func<bool> UserChoseProxy { get; set; } = HasUserProxy;

    internal static IReadOnlyList<string> ArgumentsFor(string url, IReadOnlyList<string> options)
    {
        if (!Enabled() || options.Any(o => o is "-x" or "--proxy" or "--noproxy")) return [];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.IsLoopback || UserChoseProxy()) return [];
        var proxy = Resolve(address);
        if (proxy is null || proxy == address || proxy.Scheme is not ("http" or "https")) return [];
        return ["--proxy", proxy.GetLeftPart(UriPartial.Authority)];
    }

    private static Uri? SystemProxy(Uri address)
    {
        try
        {
            var system = HttpClient.DefaultProxy;
            return system.IsBypassed(address) ? null : system.GetProxy(address);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static bool HasUserProxy()
    {
        if (Variables.Any(v => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(v)))) return true;
        // An imported definition runs curl with -q, which reads no config file.
        if (ImportedRunScope.Active) return false;
        var folders = new[]
        {
            Environment.GetEnvironmentVariable("CURL_HOME"),
            Environment.GetEnvironmentVariable("HOME"),
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.System)
        };
        return folders.Where(f => !string.IsNullOrWhiteSpace(f))
            .SelectMany(f => new[] { ".curlrc", "_curlrc", "curlrc" }.Select(name => Path.Combine(f!, name)))
            .Any(NamesProxy);
    }

    private static bool NamesProxy(string file)
    {
        try
        {
            return File.Exists(file) && File.ReadLines(file).Any(line =>
            {
                var text = line.TrimStart().TrimStart('-');
                return text.StartsWith("proxy", StringComparison.OrdinalIgnoreCase) || text.StartsWith("preproxy", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("socks", StringComparison.OrdinalIgnoreCase)
                    || (line.TrimStart().StartsWith("-x", StringComparison.Ordinal));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
