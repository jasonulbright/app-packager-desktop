namespace ApplicationPackagerEngine.Models;

/// <summary>The failure codes of the site query, in plain words.</summary>
public static class SiteQueryFailure
{
    /// <summary>True when the failure says that no connection to the site exists.</summary>
    public static bool SiteNotReached(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_DRIVE_FAILED", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal)
            || reason.StartsWith("query timed out", StringComparison.Ordinal));

    /// <summary>The sentence for the log and the notice. A reason with no code of its own stays as it is.</summary>
    public static string Words(string? reason) => reason switch
    {
        null or "" => "The query failed and gave no reason.",
        "ERROR:CM_CMDLETS_NOT_AVAILABLE" => "The Configuration Manager console and its PowerShell module are not available on this computer.",
        "ERROR:SITE_DRIVE_FAILED" => "The site drive could not be opened. Check the site code and the SMS Provider in Settings.",
        "ERROR:SITE_CODE_MISMATCH" => "The SMS Provider does not serve this site code. Check the site code and the SMS Provider in Settings.",
        "ERROR:QUERY_FAILED"=> "The site refused or did not complete the query.",
        _ when reason.StartsWith("query timed out", StringComparison.Ordinal) => "The site did not answer: the " + reason + ".",
        _ => reason
    };

    private const int MaximumLength = 200;

    private static readonly System.Text.RegularExpressions.Regex Secret = new(
        @"(?<name>password|passwd|pwd|secret|token|api[-_ ]?key)(?<sep>\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\s;,]+)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex UrlAccount = new(
        @"(?<=://)[^/\s:@]+:[^/\s@]*@", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The reason as a tooltip or a log line may show it: one line of at most 200 characters, with a value that follows password, pwd,
    /// secret, token or api key masked and the account part of a URL removed. A failure text is read from an exception of the
    /// provider connection, and such a text can repeat what the caller sent.
    /// </summary>
    public static string Safe(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "";
        var text = UrlAccount.Replace(reason, "");
        text = Secret.Replace(text, m => m.Groups["name"].Value + m.Groups["sep"].Value + "***");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length <= MaximumLength ? text : text[..(MaximumLength - 3)].TrimEnd() + "...";
    }
}
