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

    /// <summary>The reason as a tooltip or a log line may show it.</summary>
    public static string Safe(string? reason) => reason ?? "";
}
