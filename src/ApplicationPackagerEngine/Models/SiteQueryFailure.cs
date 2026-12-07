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

    // The text that Mask reads is cut here, so that the cost of the patterns stays bounded on the UI thread. A failure text is short; a text
    // that is longer is not an answer of the site that anybody reads whole.
    private const int MaximumInput = 8192;

    // Every pattern has a time limit. A text that runs into it is hidden whole.
    private static readonly TimeSpan MatchLimit = TimeSpan.FromMilliseconds(250);

    // The names of a credential. The text before a name can be part of a longer word (access_token, AccessToken, DbPassword), so no word
    // boundary stands before it, except for the short "pw". After a name come an optional quote and the separator, so "passwords=none" stays.
    private const string Names = @"password|passwd|pwd|secret|token|api[-_ ]?key|(?<![A-Za-z])pw";
    private const System.Text.RegularExpressions.RegexOptions Options =
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

    private static System.Text.RegularExpressions.Regex Make(string pattern) => new(pattern, Options, MatchLimit);

    // user:password@ of a URL, before the first slash of the path. The password can hold a slash, so the part runs to the first at-sign of
    // the word. The user (or the host, when the text is a port and a path) stays; the rest up to the at-sign is hidden: "svc:***@cm01/x".
    // "host:80/path" is a port and a path, not an account: a number after the colon that a slash, a space or the end follows is a port,
    // unless an at-sign follows in the same word ("svc:1234/abc@cm01" is an account whose password is 1234/abc).
    private static readonly System.Text.RegularExpressions.Regex UrlAccount =
        Make(@"(?<=://)(?<user>[^/\s:@]+):(?!\d+(?:/|\s|$)(?!\S*@))[^@\s]+@");

    // Bearer and Basic credentials. After "Authorization:" the word is always a credential. Without it, a Bearer word is a credential unless
    // it is a word that a sentence about the scheme uses ("Bearer authentication required"), and a Basic word is one when it looks like a
    // credential: a digit, a symbol, or a capital letter after its first letter ("Basic settings are missing" stays).
    private static readonly System.Text.RegularExpressions.Regex Scheme =
        Make(@"(?<auth>\bAuthorization\s*[:=]\s*)?\b(?<scheme>Bearer|Basic)\s+(?<token>[A-Za-z0-9._~+/=\-]+)");

    private static readonly HashSet<string> BearerWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "authentication", "authorization", "auth", "token", "tokens", "token-based", "scheme", "header", "credentials", "access", "required", "is", "was",
        "not", "missing", "expired", "invalid", "realm", "challenge", "and", "or", "the", "a", "an", "only", "support", "supported", "type", "mode"
    };

    private static bool LooksLikeCredential(string word)
    {
        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            if (char.IsLetter(c))
            {
                if (i > 0 && char.IsUpper(c)) return true;
                continue;
            }
            // A hyphen between two letters joins words ("token-based"); any other digit or symbol marks a credential.
            if (c == '-' && i > 0 && i < word.Length - 1 && char.IsLetter(word[i - 1]) && char.IsLetter(word[i + 1])) continue;
            return true;
        }
        return false;
    }

    private static string MaskScheme(System.Text.RegularExpressions.Match m)
    {
        var scheme = m.Groups["scheme"].Value;
        var token = m.Groups["token"].Value;
        // The sentence marks at the end of the word are not part of it.
        var core = token.TrimEnd('.', ',', ';');
        var tail = token[core.Length..];
        var masked = m.Groups["auth"].Success
            || (scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ? !BearerWords.Contains(core) : core.Length >= 8 && LooksLikeCredential(core));
        return masked ? m.Groups["auth"].Value + scheme + " ***" + tail : m.Value;
    }

    // -Password value and --password value
    private static readonly System.Text.RegularExpressions.Regex Flag =
        Make(@"(?<![\w-])(?<flag>-{1,2}(?:" + Names + @"))\s+(?:""[^""]*""|'[^']*'|\S+)");

    // name=value. An unquoted value runs to the next semicolon, ampersand or line end, so a value with spaces is masked whole.
    private static readonly System.Text.RegularExpressions.Regex Assignment =
        Make(@"(?<name>[""']?(?:" + Names + @")[""']?)(?<sep>\s*=\s*)(?:""[^""]*""|'[^']*'|\{[^}]*\}|[^;&\r\n]+)");

    // name: value and "name":"value". A quoted value is masked. A bare value is masked to the end of its clause: a semicolon, a comma, an
    // ampersand, the end of the line, or the first full stop, exclamation mark or question mark that a space or the end follows ("password:
    // abc. Retry later" keeps the second sentence). The value stays visible when the name stands in a sentence: the word before the name is a
    // cue ("Invalid token: signature mismatch", "The token: expired.") or the first word of the value is a word of structure (and the word after a cue is a plain word) ("Password: The
    // user name or password is incorrect"). Any other word, also "login" or "valid", is taken as the value.
    private static readonly System.Text.RegularExpressions.Regex Colon =
        Make(@"(?<name>[""']?(?:" + Names + @")[""']?)(?<sep>\s*:\s*)(?:(?<quoted>""[^""]*""|'[^']*'|\{[^}]*\})|(?<word>[^\s;,&""']+))");

    private static readonly System.Text.RegularExpressions.Regex WordBefore = Make(@"(?<word>[A-Za-z]+)\s*$");

    private static readonly HashSet<string> CueWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "invalid", "incorrect", "wrong", "bad", "expired", "missing", "empty", "blank"
    };

    private static readonly HashSet<string> StructureWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "is", "was", "are", "were", "be", "been", "not", "no", "never", "always", "and", "or", "of", "to", "for", "in", "on", "at",
        "by", "with", "that", "this", "these", "those", "it", "its", "your", "you", "must", "cannot", "can't", "could", "did", "does", "do", "has",
        "had", "have", "will", "would", "should", "too", "either"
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
            var first = word.Value.TrimEnd('.', ':', '!', '?');
            // After a cue the value is kept only when it is a plain lower-case word ("expired", "signature"): "The token: Hunter2" hides it.
            var keep = word.Success && (StructureWords.Contains(first) || (!LooksLikeCredential(first) && CueBefore(text, match.Index)));
            position = match.Index + match.Length;
            if (keep) result.Append(match.Value);
            else
            {
                result.Append(match.Groups["name"].Value).Append(match.Groups["sep"].Value).Append("***");
                if (word.Success) position = EndOfValue(text, word.Index);
            }
            match = Colon.Match(text, position);
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    private static bool CueBefore(string text, int index)
    {
        var before = WordBefore.Match(text[..index]);
        return before.Success && CueWords.Contains(before.Groups["word"].Value);
    }

    // From the start of the first word of a bare value to the end of its clause or sentence.
    private static int EndOfValue(string text, int position)
    {
        while (position < text.Length)
        {
            var c = text[position];
            if (";,&\r\n".IndexOf(c) >= 0) break;
            if ((c == '.' || c == '!' || c == '?') && (position + 1 == text.Length || char.IsWhiteSpace(text[position + 1]))) break;
            position++;
        }
        return position;
    }

    private static readonly System.Text.RegularExpressions.Regex Spaces = Make(@"\s+");

    /// <summary>
    /// The reason with a credential masked, and nothing else changed: a value after password, pwd, pw, secret, token or api key (in the forms
    /// name=value, name: value, "name":"value", -Password value and in a connection string; the name can end a longer word, as in access_token
    /// or DbPassword), the account part of a URL and the value of a Bearer or Basic header. A failure text is read from an exception of the
    /// provider connection, and such a text can repeat what the caller sent. The text is cut at 8 KB first, and a text that makes a pattern
    /// run past its time limit is hidden whole.
    /// </summary>
    public static string Mask(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        if (reason.Length > MaximumInput)
        {
            var cut = char.IsHighSurrogate(reason[MaximumInput - 1]) ? MaximumInput - 1 : MaximumInput;
            reason = reason[..cut] + "...";
        }
        try
        {
            var text = UrlAccount.Replace(reason, m => m.Groups["user"].Value + ":***@");
            text = Scheme.Replace(text, MaskScheme);
            text = Flag.Replace(text, m => m.Groups["flag"].Value + " ***");
            text = Assignment.Replace(text, m => m.Groups["name"].Value + m.Groups["sep"].Value + "***");
            return MaskColon(text);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return "***";
        }
    }

    /// <summary>
    /// The reason as a tooltip or a notice may show it: masked, one line, at most 200 characters, never cut inside a surrogate pair. The log
    /// line keeps the detail: it uses <see cref="Mask"/>.
    /// </summary>
    public static string Safe(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "";
        var text = Spaces.Replace(Mask(reason), " ").Trim();
        if (text.Length <= MaximumLength) return text;
        var cut = MaximumLength - 3;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "...";
    }
}
