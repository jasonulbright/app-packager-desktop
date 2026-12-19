namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The Title Case rule of decision D-103 for the text of buttons, headers, menu items, check boxes, field labels, check names and window titles.
/// A small word stays lowercase except as the first word of the text, of a clause (after a colon or a full stop) or of a parenthesis, and as the last word of the text (Available To, Created By, as the earlier sweeps wrote them). A hyphenated
/// or slashed word is checked part by part: each part starts with a capital letter, and a small word in it may use either case (Up-to-Date, Built-In).
/// A word that starts with a digit, holds a dot or an underscore, or is a name with an inner capital (uberAgent) is a name or a file name and passes.
/// </summary>
internal static class TitleCaseRule
{
    internal static readonly string[] SmallWords = ["a", "an", "the", "and", "or", "of", "in", "on", "to", "for", "by", "at", "with", "vs"];

    // Command-line switch names that a label shows as typed.
    private static readonly string[] SwitchNames = ["forceinstall"];

    private static bool IsSmall(string word) => SmallWords.Contains(word, StringComparer.OrdinalIgnoreCase);

    /// <summary>Why the text is not in Title Case, or null when it is.</summary>
    internal static string? Problem(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i].Trim(',', ':', ';', '(', ')', '?', '!', '.', '"', '\'');
            if (words[i].StartsWith('.') && words[i].Length > 1 && char.IsLetter(words[i][1])) continue; // a file extension such as .intunewin
            if (word.Length == 0 || word == "-" || !char.IsLetter(word[0])) continue;
            if (word.Contains('.') || word.Contains('_') || word.Contains('\\') || word.Contains('%') || word.Contains('{')) continue;
            // The product term "Configuration Manager console" keeps its spelling (TooltipReview6Tests).
            if (word == "console" && i > 0 && words[i - 1].TrimEnd(',', ':') == "Manager") continue;
            if (SwitchNames.Contains(word, StringComparer.Ordinal) || IsArchitecture(word)) continue;

            // A compound is checked part by part before the whole-token exemption, so "neighbor/Default DP" is rejected.
            var parts = word.Split('-', '/');
            if (parts.Length > 1)
            {
                foreach (var part in parts)
                    if (part.Length > 0 && char.IsLetter(part[0]) && !IsSmall(part) && !IsNameWithInnerCapital(part) && !char.IsUpper(part[0])) return $"'{part}' starts with a lowercase letter";
                continue;
            }
            if (IsNameWithInnerCapital(word)) continue;

            if (IsSmall(word))
            {
                var startsClause = i == 0 || i == words.Length - 1 || words[i - 1].EndsWith(':') || words[i - 1].EndsWith('.') || words[i].StartsWith('(');
                if (i == 0 && !char.IsUpper(word[0])) return $"'{word}' starts with a lowercase letter";
                if (!startsClause && !string.Equals(word, word.ToLowerInvariant(), StringComparison.Ordinal)) return $"'{word}' is a small word and stays lowercase";
                continue;
            }

            if (!char.IsUpper(word[0])) return $"'{word}' starts with a lowercase letter";
        }
        return null;
    }

    private static bool IsNameWithInnerCapital(string word) => char.IsLower(word[0]) && word.Skip(1).Any(char.IsUpper);

    private static bool IsArchitecture(string word) => word.Length > 1 && word[0] == 'x' && word.Skip(1).All(char.IsDigit);
}
