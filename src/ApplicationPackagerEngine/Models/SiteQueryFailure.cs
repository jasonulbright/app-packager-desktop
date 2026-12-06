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

    /// <summary>True for a failure that no wait cures: the console or its module is missing, or the SMS Provider serves another site code. Only a change of the settings or the computer helps.</summary>
    public static bool IsPermanent(string? reason) => reason is not null
        && (reason.StartsWith("ERROR:CM_CMDLETS_NOT_AVAILABLE", StringComparison.Ordinal)
            || reason.StartsWith("ERROR:SITE_CODE_MISMATCH", StringComparison.Ordinal));

    private const int MaximumLength = 200;

    // The names of a credential. The text before a name can be part of a longer word (access_token, AccessToken, DbPassword), so no word
    // boundary stands before it, except for the short "pw". After a name come an optional quote and the separator, so "passwords=none" stays.
    private const string Names = @"password|passwd|pwd|secret|token|api[-_ ]?key|(?<![A-Za-z])pw";
    private const System.Text.RegularExpressions.RegexOptions Options =
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

    // user:password@ of a URL, before the first slash of the path. The password can hold a slash, so the part runs to the last at-sign of the
    // word. "host:80/path" is a port and a path, not an account: a number after the colon that a slash, a space or the end follows is a port,
    // unless an at-sign follows in the same word ("svc:1234/abc@cm01" is an account whose password is 1234/abc).
    private static readonly System.Text.RegularExpressions.Regex UrlAccount =
        new(@"(?<=://)[^/\s:@]+:(?!\d+(?:/|\s|$)(?!\S*@))[^@\s]+@", Options);

    // Bearer and Basic credentials of an Authorization header: a word of 8 characters or more that looks like a credential. A plain word of a
    // sentence ("Basic settings are missing", "Basic Authentication failed", "Bearer authentication required") stays: it has no digit, no symbol
    // and no capital letter after its first letter.
    private static readonly System.Text.RegularExpressions.Regex Scheme =
        new(@"\b(?<scheme>Bearer|Basic)\s+(?<token>[A-Za-z0-9._~+/=\-]{8,})", Options);

    private static bool LooksLikeCredential(string word)
    {
        for (var i = 0; i < word.Length; i++)
            if (!char.IsLetter(word[i]) || (i > 0 && char.IsUpper(word[i]))) return true;
        return false;
    }

    // -Password value and --password value
    private static readonly System.Text.RegularExpressions.Regex Flag =
        new(@"(?<![\w-])(?<flag>-{1,2}(?:" + Names + @"))\s+(?:""[^""]*""|'[^']*'|\S+)", Options);

    // name=value. An unquoted value runs to the next semicolon, ampersand or line end, so a value with spaces is masked whole.
    private static readonly System.Text.RegularExpressions.Regex Assignment =
        new(@"(?<name>[""']?(?:" + Names + @")[""']?)(?<sep>\s*=\s*)(?:""[^""]*""|'[^']*'|\{[^}]*\}|[^;&\r\n]+)", Options);

    // name: value and "name":"value". A quoted value is masked. A bare value is masked to the end of its clause (a semicolon, a comma, an
    // ampersand or the end of the line), unless its first word starts a sentence ("The token: expired.", "Invalid token: signature mismatch").
    private static readonly System.Text.RegularExpressions.Regex Colon =
        new(@"(?<name>[""']?(?:" + Names + @")[""']?)(?<sep>\s*:\s*)(?:(?<quoted>""[^""]*""|'[^']*'|\{[^}]*\})|(?<word>[^\s;,&""']+))", Options);

    // The words that follow "password:" or "token:" in a sentence of an error text; any other word there starts the value.
    private static readonly HashSet<string> SentenceWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "is", "was", "are", "were", "be", "been", "not", "no", "never", "always", "and", "or", "of", "to", "for", "in", "on", "at",
        "by", "with", "that", "this", "these", "those", "it", "its", "your", "you", "must", "cannot", "can't", "could", "did", "does", "do", "has",
        "had", "have", "will", "would", "should", "too", "either", "incorrect", "invalid", "expired", "missing", "required", "empty", "wrong",
        "null", "none", "blank", "mismatch", "rejected", "refused", "denied", "revoked", "unavailable", "failed", "valid", "unknown", "unchanged",
        "changed", "cleared", "reset", "locked", "disabled", "enabled", "set", "found", "used", "needed", "expected", "supplied", "provided",
        "specified", "received", "accepted", "ok", "policy", "signature", "requires", "length", "complexity", "format", "authentication",
        "authorization", "credentials", "account", "user", "username", "login", "logon", "must", "please", "check", "verify", "see", "contains",
        "cannot", "too", "expiry", "lifetime", "hash", "validation", "exceeds", "exceeded", "shorter", "longer"
    };

    private static string MaskColon(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        var position = 0;
        var match = Colon.Match(text);
        while (match.Success)
        {
            result.Append(text, position, match.Index - position);
            var word = match.Groups["word"];
            if (word.Success && SentenceWords.Contains(word.Value.TrimEnd('.', ':', '!', '?')))
            {
                result.Append(match.Value);
                position = match.Index + match.Length;
            }
            else
            {
                result.Append(match.Groups["name"].Value).Append(match.Groups["sep"].Value).Append("***");
                position = match.Index + match.Length;
                // A bare value runs to the end of its clause: "password: correct horse battery staple" hides all four words.
                if (word.Success)
                    while (position < text.Length && ";,&\r\n".IndexOf(text[position]) < 0) position++;
            }
            match = Colon.Match(text, position);
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    /// <summary>
    /// The reason with a credential masked, and nothing else changed: a value after password, pwd, pw, secret, token or api key (in the forms
    /// name=value, name: value, "name":"value", -Password value and in a connection string; the name can end a longer word, as in access_token
    /// or DbPassword), the account part of a URL and the value of a Bearer or Basic header. A failure text is read from an exception of the
    /// provider connection, and such a text can repeat what the caller sent.
    /// </summary>
    public static string Mask(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        var text = UrlAccount.Replace(reason, "");
        text = Scheme.Replace(text, m => LooksLikeCredential(m.Groups["token"].Value) ? m.Groups["scheme"].Value + " ***" : m.Value);
        text = Flag.Replace(text, m => m.Groups["flag"].Value + " ***");
        text = Assignment.Replace(text, m => m.Groups["name"].Value + m.Groups["sep"].Value + "***");
        text = MaskColon(text);
        return text;
    }

    /// <summary>
    /// The reason as a tooltip or a notice may show it: masked, one line, at most 200 characters, never cut inside a surrogate pair. The log
    /// line keeps the detail: it uses <see cref="Mask"/>.
    /// </summary>
    public static string Safe(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "";
        var text = System.Text.RegularExpressions.Regex.Replace(Mask(reason), @"\s+", " ").Trim();
        if (text.Length <= MaximumLength) return text;
        var cut = MaximumLength - 3;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "...";
    }
}
