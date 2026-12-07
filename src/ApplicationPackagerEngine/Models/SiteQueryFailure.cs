namespace ApplicationPackagerEngine.Models;

/// <summary>
/// The failure codes of the site query. The strip, the notice and the announcement show a reason from a fixed vocabulary (<see cref="Words"/>,
/// <see cref="Safe"/>). The log shows no text of a failure either: <see cref="Describe"/> gives the stable code, the type of the exception and
/// the same sentence. The text of an exception or of a query result can name an account or repeat a value that was sent, and no rule can
/// tell a credential from a word, so that text goes nowhere: not to the state, not to the screen and not to the log.
/// </summary>
public static class SiteQueryFailure
{
    /// <summary>True when the failure says that no connection to the site exists.</summary>
    public static bool SiteNotReached(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_DRIVE_FAILED", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal)
            || reason.StartsWith("query timed out", StringComparison.Ordinal));

    /// <summary>Said when the failure has no reason.</summary>
    public const string NoReason = "The query failed and gave no reason.";

    /// <summary>Said when the failure is none of the known ones. The detail is in the log.</summary>
    public const string UnknownReason = "The reason is not known. The log has the detail.";

    /// <summary>Said when the site did not answer in time.</summary>
    public const string NoAnswer = "The site did not answer.";

    /// <summary>Said when the test itself ran past its time limit.</summary>
    public const string TestTimeout = "The connection test did not finish in time.";

    private const string ConsoleMissing = "The Configuration Manager console and its PowerShell module are not available on this computer.";
    private const string DriveFailed = "The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong.";
    private const string CodeMismatchSentence = "The SMS Provider does not serve this site code. The site code or the SMS Provider in Settings may be wrong.";
    private const string QueryRefused = "The site refused or did not complete the query.";
    private const string AccessRefused = "ConfigMgr denied access. Your account may lack rights for the site.";
    private const string NotReachable = "The SMS Provider cannot be reached. The network or the host name in Settings may be wrong.";

    private static readonly HashSet<string> Vocabulary = new(StringComparer.Ordinal)
    {
        NoReason, UnknownReason, NoAnswer, TestTimeout, ConsoleMissing, DriveFailed, CodeMismatchSentence, QueryRefused, AccessRefused, NotReachable
    };

    // The code of each sentence of the vocabulary, and the codes that the log shows. A code is one of this fixed set: it is never a part of a text.
    private const string CodeNone = "none";
    private const string CodeUnknown = "unknown";
    private const string CodeTimeout = "timeout";
    private const string CodeAccessDenied = "access denied";
    private const string CodeUnreachable = "unreachable";
    private const string CodeConsole = "ERROR:CM_CMDLETS_NOT_AVAILABLE";
    private const string CodeDrive = "ERROR:SITE_DRIVE_FAILED";
    private const string CodeMismatch = "ERROR:SITE_CODE_MISMATCH";
    private const string CodeQuery = "ERROR:QUERY_FAILED";
    private const string ExitPrefix = "query exited ";

    /// <summary>
    /// The stable code of a failure for the log: one of ERROR:CM_CMDLETS_NOT_AVAILABLE, ERROR:SITE_DRIVE_FAILED, ERROR:SITE_CODE_MISMATCH,
    /// ERROR:QUERY_FAILED, query exited N (the exit code of the query script), timeout, access denied, unreachable, unknown, or none for no reason. Never a part of the text.
    /// </summary>
    public static string Code(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return CodeNone;
        if (reason.StartsWith(CodeConsole, StringComparison.Ordinal)) return CodeConsole;
        if (reason.StartsWith(CodeDrive, StringComparison.Ordinal)) return CodeDrive;
        if (reason.StartsWith(CodeMismatch, StringComparison.Ordinal)) return CodeMismatch;
        if (reason.StartsWith(CodeQuery, StringComparison.Ordinal)) return CodeQuery;
        // "query exited 3": the exit code of the query script, kept as a number. The number is the only part of the text that the code keeps.
        if (reason.StartsWith(ExitPrefix, StringComparison.Ordinal) && reason.Length <= ExitPrefix.Length + 4
            && int.TryParse(reason.AsSpan(ExitPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var exit))
            return ExitPrefix + exit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (reason == NoReason) return CodeNone;
        if (reason == UnknownReason) return CodeUnknown;
        if (reason == NoAnswer || reason == TestTimeout || reason.StartsWith("query timed out", StringComparison.Ordinal)
            || Has(reason, "timed out") || Has(reason, "timeout") || Has(reason, "did not answer")) return CodeTimeout;
        if (reason == AccessRefused || Has(reason, "access is denied") || Has(reason, "access denied") || Has(reason, "unauthorized") || Has(reason, "denied access"))
            return CodeAccessDenied;
        if (reason == NotReachable || Has(reason, "rpc server") || Has(reason, "unreachable") || Has(reason, "no such host") || Has(reason, "could not be resolved")
            || Has(reason, "network path") || Has(reason, "cannot be reached")) return CodeUnreachable;
        if (reason == ConsoleMissing) return CodeConsole;
        if (reason == DriveFailed) return CodeDrive;
        if (reason == CodeMismatchSentence) return CodeMismatch;
        if (reason == QueryRefused) return CodeQuery;
        return CodeUnknown;
    }

    /// <summary>
    /// The sentence for a failure code or a failure text, from the fixed vocabulary: a known code, or a text that names a timeout, a refused
    /// access or an SMS Provider that cannot be reached, has its own sentence; any other text is <see cref="UnknownReason"/>. The text itself
    /// is never part of the result.
    /// </summary>
    public static string Words(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return NoReason;
        if (Vocabulary.Contains(reason)) return reason;
        return Code(reason) switch
        {
            CodeConsole => ConsoleMissing,
            CodeDrive => DriveFailed,
            CodeMismatch => CodeMismatchSentence,
            CodeQuery => QueryRefused,
            CodeTimeout => NoAnswer,
            CodeAccessDenied => AccessRefused,
            CodeUnreachable => NotReachable,
            _ => UnknownReason
        };
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>The reason as the strip, a notice or a tooltip shows it: a sentence of the vocabulary, or an empty text for no reason.</summary>
    public static string Safe(string? reason) => string.IsNullOrWhiteSpace(reason) ? "" : Words(reason);

    /// <summary>
    /// What the log says about a failure: the stable code, the type of the exception when there is one, and the sentence of the vocabulary.
    /// The text of the failure and the text of the exception, the inner exceptions included, are not part of it. The code is read from the
    /// reason of the result, or, for an exception, from its message; only the code is kept.
    /// </summary>
    public static string Describe(string? reason, Exception? exception = null)
    {
        var source = string.IsNullOrWhiteSpace(reason) && exception is not null ? exception.Message : reason;
        var type = exception is null ? "" : $" Type {Token(exception.GetType().Name)}.";
        return $"Code {Code(source)}.{type} {Words(source)}";
    }

    /// <summary>The site and the host of a log line, each cut to the characters of a name. A value of the settings cannot carry free text into the log.</summary>
    public static string Place(string? siteCode, string? host) => $"site {Token(siteCode)} on {Token(host)}";

    // A name: letters, digits, dot, hyphen, underscore. Any other character is a question mark. At most 64 characters.
    private static string Token(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "none";
        var text = value.Trim();
        var length = Math.Min(text.Length, 64);
        var result = new System.Text.StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            var c = text[i];
            result.Append(c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '-' or '_' ? c : '?');
        }
        return result.ToString();
    }

    /// <summary>True for a failure that no wait cures: the console or its module is missing, or the SMS Provider serves another site code. Only a change of the settings or the computer helps.</summary>
    public static bool IsPermanent(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal));
}
