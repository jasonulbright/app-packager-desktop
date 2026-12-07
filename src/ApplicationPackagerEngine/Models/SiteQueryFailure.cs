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

    /// <summary>Said when the failure is none of the known ones. The text of such a failure goes nowhere, so the sentence says no more than that.</summary>
    public const string UnknownReason = "The reason is not known.";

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
        // "query exited 3": the exit code of the query script. Only the number is kept: an optional minus sign and digits, nothing of the text after it.
        if (reason.StartsWith(ExitPrefix, StringComparison.Ordinal)) return ExitCode(reason.AsSpan(ExitPrefix.Length));
        // An ERROR code that this list does not know: the code is kept (capital letters, digits and underscores, at most 40), nothing of the text after it.
        if (ErrorCode(reason) is { } error) return error;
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

    // "query exited N": N is kept when it is an integer of at most ten digits. A longer number or a text is kept as a fixed word, so the code stays short and safe.
    private static string ExitCode(ReadOnlySpan<char> rest)
    {
        var at = 0;
        var negative = rest.Length > 0 && rest[0] == '-';
        if (negative) at = 1;
        var start = at;
        while (at < rest.Length && rest[at] is >= '0' and <= '9') at++;
        var digits = rest[start..at].TrimStart('0');
        if (at == start) return ExitPrefix + "unreadable";
        if (digits.Length > 10) return ExitPrefix + "out of range";
        if (digits.Length == 0) return ExitPrefix + "0";
        return ExitPrefix + (negative ? "-" : "") + digits.ToString();
    }

    private static string? ErrorCode(string reason)
    {
        const string prefix = "ERROR:";
        if (!reason.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var at = prefix.Length;
        // A code starts with a capital letter (A to Z): an underscore or a digit first is no code.
        if (at >= reason.Length || reason[at] is not (>= 'A' and <= 'Z')) return null;
        while (at < reason.Length && at - prefix.Length < 40 && (reason[at] is (>= 'A' and <= 'Z') or '_' || (at > prefix.Length && reason[at] is >= '0' and <= '9'))) at++;
        // A code has at least two characters, and ends where a letter, a digit or an underscore no longer follows.
        if (at - prefix.Length < 2 || (at < reason.Length && (char.IsAsciiLetterOrDigit(reason[at]) || reason[at] == '_'))) return null;
        return reason[..at];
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

    /// <summary>
    /// What a log line or a screen says about an exception that is no query of the site (a publish step, a staging step, an import, a connection test of
    /// another service): the type of the exception and one fixed sentence. The text of the exception, its stack and its inner exceptions are not part of it.
    /// A text that the app wrote itself, with no exception text inside, is written as it is.
    /// </summary>
    public static string SafeFailureLine(Exception exception) => $"Type {Token(exception.GetType().Name)}. The step failed.";

    /// <summary>
    /// The log line of a refusal: the message as it is when the app wrote it (<see cref="AppRefusalException"/>, <c>InstallerAnalysisException</c>), the safe line for every other exception.
    /// </summary>
    public static string RefusalLine(Exception exception) =>
        exception is AppRefusalException or Services.InstallerAnalysisException ? exception.Message : SafeFailureLine(exception);

    /// <summary>
    /// The site and the host of a log line, as the settings hold them. They come from the settings, not from the text of a failure. Only the characters that
    /// can break a line or forge another one (control characters, line and paragraph separators) are removed; a host name keeps its form (an IPv6 address,
    /// a name with other letters, "host,port") up to 255 characters.
    /// </summary>
    public static string Place(string? siteCode, string? host) => $"site {Token(siteCode)} on {Token(host)}";

    private const int TokenLength = 255;

    /// <summary>True for a category that a log line must not carry: control, format (tag characters, bidi marks, zero-width characters), private use, not assigned.</summary>
    private static bool Hidden(System.Globalization.UnicodeCategory category) => category is
        System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.OtherNotAssigned
        or System.Globalization.UnicodeCategory.Surrogate;

    /// <summary>
    /// True for a code point that draws nothing although its category is a letter, a mark or a symbol: the Hangul fillers, the combining grapheme joiner,
    /// the variation selectors, the Mongolian free variation selectors, the Khmer inherent vowels and the blank braille pattern (Default_Ignorable_Code_Point of
    /// the Unicode standard, and the blank braille). A host made of them would read as empty text in the log line.
    /// </summary>
    private static bool NoGlyph(int codePoint) => codePoint is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5
        or (>= 0x180B and <= 0x180F) or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x206F)
        or 0x2800 or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or 0xFFA0 or (>= 0xFFF0 and <= 0xFFF8)
        or (>= 0x1BCA0 and <= 0x1BCA3) or (>= 0x1D173 and <= 0x1D17A) or (>= 0xE0000 and <= 0xE0FFF);

    private static string Token(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "none";
        var text = value.Trim();
        var result = new System.Text.StringBuilder(Math.Min(text.Length, TokenLength));
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                // A pair is one character: it goes whole or not at all, so the cut at the limit never splits it. Its category is the category of the
                // whole code point (the tag characters U+E0001 to U+E007F and U+1D173 are format characters, planes 15 and 16 are private use).
                if (result.Length + 2 > TokenLength) break;
                if (!Hidden(System.Globalization.CharUnicodeInfo.GetUnicodeCategory(text, i)) && !NoGlyph(char.ConvertToUtf32(c, text[i + 1])))
                {
                    result.Append(c).Append(text[i + 1]);
                }
                i++;
                continue;
            }
            if (result.Length >= TokenLength) break;
            // A lone half of a pair is no character. Control characters (Cc), format characters (Cf: bidi overrides, zero-width characters, the byte order mark)
            // and the line and paragraph separators can break a line, forge another one or hide text: they are removed.
            if (char.IsSurrogate(c) || c is '\u2028' or '\u2029' || NoGlyph(c) || Hidden(System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c))) continue;
            result.Append(c);
        }
        // A token that nothing readable is left of (nothing, or only white space) is unreadable: it reads "none".
        var cleaned = result.ToString().Trim();
        return cleaned.Length == 0 ? "none" : cleaned;
    }

    /// <summary>
    /// The one line that the log gets for a connection test that failed, from the page and from the reconnector alike: the kind of the test, the
    /// site and host, the stable code, the type of the exception and the sentence of the vocabulary. It holds no number of a test and no text of the failure.
    /// </summary>
    public static string FailureLine(bool background, string? siteCode, string? host, string? reason, Exception? exception = null) =>
        $"ConfigMgr: Connection failed ({(background ? "background" : "operator")} test, {Place(siteCode, host)}). {Describe(reason, exception)}";

    /// <summary>True for a failure that no wait cures: the console or its module is missing, or the SMS Provider serves another site code. Only a change of the settings or the computer helps.</summary>
    public static bool IsPermanent(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal));
}
