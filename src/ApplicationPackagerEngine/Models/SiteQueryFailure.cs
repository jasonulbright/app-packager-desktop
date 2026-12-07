namespace ApplicationPackagerEngine.Models;

/// <summary>
/// The failure codes of the site query. The strip, the notice and the announcement show a reason from a fixed vocabulary (<see cref="Words"/>,
/// <see cref="Safe"/>): never the text of an exception, so there is nothing to mask there. The log keeps the detail, with a credential hidden by
/// <see cref="Mask"/>.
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
    private const string DriveFailed = "The site drive could not be opened. Check the site code and the SMS Provider in Settings.";
    private const string CodeMismatch = "The SMS Provider does not serve this site code. Check the site code and the SMS Provider in Settings.";
    private const string QueryRefused = "The site refused or did not complete the query.";
    private const string AccessRefused = "ConfigMgr denied access. Check the rights of your account for the site.";
    private const string NotReachable = "The SMS Provider cannot be reached. Check the network and the host name in Settings.";

    private static readonly HashSet<string> Vocabulary = new(StringComparer.Ordinal)
    {
        NoReason, UnknownReason, NoAnswer, TestTimeout, ConsoleMissing, DriveFailed, CodeMismatch, QueryRefused, AccessRefused, NotReachable
    };

    /// <summary>
    /// The sentence for a failure code or a failure text, from the fixed vocabulary: a known code, or a text that names a timeout, a refused
    /// access or an SMS Provider that cannot be reached, has its own sentence; any other text is <see cref="UnknownReason"/>. The text itself
    /// is never part of the result.
    /// </summary>
    public static string Words(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return NoReason;
        if (Vocabulary.Contains(reason)) return reason;
        return reason switch
        {
            "ERROR:CM_CMDLETS_NOT_AVAILABLE" => ConsoleMissing,
            "ERROR:SITE_DRIVE_FAILED" => DriveFailed,
            "ERROR:SITE_CODE_MISMATCH" => CodeMismatch,
            "ERROR:QUERY_FAILED" => QueryRefused,
            _ when Has(reason, "timed out") || Has(reason, "timeout") || Has(reason, "did not answer") => NoAnswer,
            _ when Has(reason, "access is denied") || Has(reason, "access denied") || Has(reason, "unauthorized") || Has(reason, "denied access") => AccessRefused,
            _ when Has(reason, "rpc server") || Has(reason, "unreachable") || Has(reason, "no such host") || Has(reason, "could not be resolved")
                   || Has(reason, "network path") || Has(reason, "cannot be reached") => NotReachable,
            _ => UnknownReason
        };
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>The reason as the strip, a notice or a tooltip shows it: a sentence of the vocabulary, or an empty text for no reason.</summary>
    public static string Safe(string? reason) => string.IsNullOrWhiteSpace(reason) ? "" : Words(reason);

    /// <summary>True for a failure that no wait cures: the console or its module is missing, or the SMS Provider serves another site code. Only a change of the settings or the computer helps.</summary>
    public static bool IsPermanent(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal));

    // The text that Mask reads is cut here. A failure text is short.
    private const int MaximumInput = 8192;

    // The words after which the rest of the line is a credential. The text before a word can be part of a longer word (access_token, DbPassword),
    // so no boundary stands before it. After a word come an optional "s" or quote, then a colon, an equals sign or white space.
    private static readonly string[] Keywords =
    [
        "password", "passwd", "pwd", "pw", "secret", "token", "api key", "api-key", "api_key", "apikey", "credential", "authorization", "bearer",
        "basic", "negotiate", "ntlm", "digest", "key"
    ];

    /// <summary>
    /// The reason for the log, with a credential hidden. One linear pass; the design is to hide more than needed, never less:
    /// 1. The text is cut at 8 KB.
    /// 2. In a URL, the user information is replaced by <c>***@</c>: everything between <c>://</c> and the last at-sign of the word, before
    ///    the first <c>?</c> or <c>#</c>. A word whose path holds an at-sign but whose host part has no user information keeps its host.
    /// 3. After a word such as password, secret, token, key, authorization, bearer or basic, followed by a colon, an equals sign or white
    ///    space, the rest of the line is hidden, an unterminated quote included.
    /// The result can hide a harmless word that follows such a name ("Basic settings are missing" becomes "Basic ***").
    /// </summary>
    public static string Mask(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        if (reason.Length > MaximumInput)
        {
            var cut = char.IsHighSurrogate(reason[MaximumInput - 1]) ? MaximumInput - 1 : MaximumInput;
            reason = reason[..cut] + "...";
        }
        return HideKeywordValues(HideUrlAccounts(reason));
    }

    private static string HideUrlAccounts(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        var position = 0;
        var mark = text.IndexOf("://", StringComparison.Ordinal);
        while (mark >= 0)
        {
            var start = mark + 3;
            // The word runs to white space; the user information ends at the last at-sign before a query or a fragment.
            var at = -1;
            var firstSlash = -1;
            var firstColon = -1;
            var i = start;
            for (; i < text.Length && !char.IsWhiteSpace(text[i]); i++)
            {
                var c = text[i];
                if (c is '?' or '#') { i = SkipWord(text, i); break; }
                if (c == '/' && firstSlash < 0) firstSlash = i;
                if (c == ':' && firstColon < 0) firstColon = i;
                if (c == '@') at = i;
            }
            // A path with an at-sign and no user information ("host/path@x") keeps its host: user information has a colon before any slash,
            // or no slash at all.
            var userInformation = at >= 0 && (firstSlash < 0 || firstSlash > at || (firstColon >= 0 && firstColon < firstSlash));
            if (userInformation)
            {
                result.Append(text, position, start - position).Append("***@");
                position = at + 1;
            }
            mark = text.IndexOf("://", Math.Max(i, start), StringComparison.Ordinal);
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    private static int SkipWord(string text, int index)
    {
        while (index < text.Length && !char.IsWhiteSpace(text[index])) index++;
        return index;
    }

    private static string HideKeywordValues(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        var position = 0;
        var i = 0;
        while (i < text.Length)
        {
            var end = KeywordEnd(text, i);
            if (end < 0) { i++; continue; }
            // The name stays, the value to the end of the line goes.
            var valueStart = end;
            while (valueStart < text.Length && text[valueStart] is ' ' or '\t') valueStart++;
            if (valueStart >= text.Length || text[valueStart] is '\r' or '\n') { i = end; continue; }
            var lineEnd = valueStart;
            while (lineEnd < text.Length && text[lineEnd] is not ('\r' or '\n')) lineEnd++;
            result.Append(text, position, end - position).Append(" ***");
            position = lineEnd;
            i = lineEnd;
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    // The end of a name and its separator at the index, or -1. The separator is a colon or an equals sign (with an optional quote before it), or white space.
    private static int KeywordEnd(string text, int index)
    {
        foreach (var word in Keywords)
        {
            if (string.Compare(text, index, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
            var i = index + word.Length;
            if (i < text.Length && (text[i] is 's' or 'S')) i++;
            if (i < text.Length && text[i] is '"' or '\'') i++;
            var separated = i < text.Length && text[i] is ':' or '=';
            if (separated) return i + 1;
            if (i < text.Length && text[i] is ' ' or '\t') return i;
        }
        return -1;
    }
}
