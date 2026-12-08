using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Decides whether a ConfigMgr Application title is a packaged title of a CMName. Check
/// ConfigMgr runs <see cref="PowerShellFunctions"/> inside its Windows PowerShell query and
/// Discover runs <see cref="Matches"/>; both carry the same rule.
/// </summary>
/// <remarks>
/// A packaged title holds the words of CMName in order, with only release details around
/// them: a version, qualifiers in parentheses, an architecture, and after the last word
/// optionally " - " and the rest of the title. The word after the dash is a version ("1.2.3",
/// "v2", "1.2.3-beta", not "2FA" or "3D"), the word "Latest", a parenthetical or a qualifier
/// word. One exception: when the title continues the last word of CMName as a version right
/// before the dash, the dash may also be followed by "Windows Server Hosting" and release
/// details ("Microsoft .NET 8.0.31 - Windows Server Hosting"). Qualifier words of CMName may
/// stand after the dash part ("AxCrypt (x64)" finds "AxCrypt - 3.1.42.0 (x64)"). A word of CMName that ends in a number
/// may continue as a version ("18" as "18.5.1.1") or carry an architecture ("7" as "7-x64").
/// Any other word names a different product: "Git" must not find "Git Extensions" or
/// "Git - Extensions", and "Mozilla Firefox" must not find "Mozilla Firefox ESR".
/// Installer method (EXE, MSI) and architecture are qualifier classes. When CMName and the
/// title both carry a class, the normalized values must be equal (amd64 and 64-bit are x64,
/// 32-bit is x86), or "OpenJDK 17 (EXE)" counts as managed by "OpenJDK 17 (MSI) (EXE)". A
/// CMName word that holds only qualifiers of classes the title does not carry is optional.
/// </remarks>
public static partial class MecmApplicationTitleRule
{
    private const string QualifierPatternText = @"(?i)(?<![a-z0-9])(exe|msi|x64|x86|arm64|amd64|32-bit|64-bit)(?![a-z0-9])";
    private const string TokenPatternText = @"\([^)]*\)|\S+";
    // A "." suffix group must not start with a digit, or "2.3D" passes as "2" plus ".3D".
    private const string VersionPatternText = @"v?\d+(\.\d+)*([-+_]\w+|\.[a-z_]\w*)*";
    private const string ArchitectureSuffix = "(-(x64|x86|arm64|amd64))?";
    private static readonly string[] HostingWords = ["Windows", "Server", "Hosting"];

    [GeneratedRegex(QualifierPatternText, RegexOptions.CultureInvariant)]
    private static partial Regex QualifierRegex();

    [GeneratedRegex(TokenPatternText)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"[\s()+,/]")]
    private static partial Regex QualifierSeparatorRegex();

    [GeneratedRegex(@"^(\([^)]*\)|" + VersionPatternText + @"|x64|x86|arm64|amd64)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DetailRegex();

    [GeneratedRegex(@"^(" + VersionPatternText + @"|\([^)]*\)|latest)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DashDetailRegex();

    [GeneratedRegex(@"^(January|February|March|April|May|June|July|August|September|October|November|December)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthRegex();

    [GeneratedRegex(@"^20\d\d$")]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"\d$")]
    private static partial Regex EndsInDigitRegex();

    /// <summary>
    /// The Windows PowerShell 5.1 functions Get-MecmApplicationNamePattern and
    /// Test-MecmApplicationTitle, the same rule as <see cref="NamePattern"/> and <see cref="Matches"/>.
    /// </summary>
    public const string PowerShellFunctions = """
        $script:MecmQualifierPattern = '(?i)(?<![a-z0-9])(exe|msi|x64|x86|arm64|amd64|32-bit|64-bit)(?![a-z0-9])'
        $script:MecmTitleTokenPattern = '\([^)]*\)|\S+'
        $script:MecmRegexOptions = [System.Text.RegularExpressions.RegexOptions]'IgnoreCase, CultureInvariant'
        $script:MecmVersionPattern = 'v?\d+(\.\d+)*([-+_]\w+|\.[a-z_]\w*)*'
        function Test-MecmMatch {
            param([string]$Text, [string]$Pattern)
            return [regex]::IsMatch($Text, $Pattern, $script:MecmRegexOptions)
        }
        function Get-MecmTitleQualifier {
            param([string]$Text)
            $classes = @{}
            foreach ($m in [regex]::Matches([string]$Text, $script:MecmQualifierPattern, $script:MecmRegexOptions)) {
                $value = $m.Value.ToLowerInvariant()
                $class = 'arch'
                switch ($value) {
                    'exe' { $class = 'method' }
                    'msi' { $class = 'method' }
                    'amd64' { $value = 'x64' }
                    '64-bit' { $value = 'x64' }
                    '32-bit' { $value = 'x86' }
                }
                if (-not $classes.ContainsKey($class)) { $classes[$class] = New-Object 'System.Collections.Generic.SortedSet[string]' -ArgumentList ([System.StringComparer]::Ordinal) }
                [void]$classes[$class].Add($value)
            }
            return $classes
        }
        function Test-MecmQualifierWord {
            param([string]$Word)
            if (-not (Test-MecmMatch $Word $script:MecmQualifierPattern)) { return $false }
            return [regex]::Replace([regex]::Replace($Word, $script:MecmQualifierPattern, '', $script:MecmRegexOptions), '[\s()+,/]', '').Length -eq 0
        }
        function Test-MecmQualifierEqual {
            param([string]$Word, [string]$Token)
            $wordQualifier = Get-MecmTitleQualifier $Word
            $tokenQualifier = Get-MecmTitleQualifier $Token
            foreach ($class in $wordQualifier.Keys) {
                if (-not $tokenQualifier.ContainsKey($class) -or -not $tokenQualifier[$class].SetEquals($wordQualifier[$class])) { return $false }
            }
            return $true
        }
        function Get-MecmApplicationNamePattern {
            param([string]$CMName)
            $words = @([regex]::Matches($CMName.Trim(), $script:MecmTitleTokenPattern) | ForEach-Object { $_.Value })
            $kept = @($words | Where-Object { -not (Test-MecmQualifierWord $_) })
            if ($kept.Count -eq 0) { $kept = $words }
            return (($kept -join '*') + '*')
        }
        function Test-MecmApplicationTitle {
            param([string]$CMName, [AllowEmptyString()][string]$Title)
            if ([string]::IsNullOrWhiteSpace($Title) -or [string]::IsNullOrWhiteSpace($CMName)) { return $false }
            $nameQualifier = Get-MecmTitleQualifier $CMName
            $titleQualifier = Get-MecmTitleQualifier $Title
            foreach ($class in $nameQualifier.Keys) {
                if ($titleQualifier.ContainsKey($class) -and -not $titleQualifier[$class].SetEquals($nameQualifier[$class])) { return $false }
            }
            $arch = '(-(x64|x86|arm64|amd64))?'
            $months = '^(January|February|March|April|May|June|July|August|September|October|November|December)$'
            $detail = '^(\([^)]*\)|' + $script:MecmVersionPattern + '|x64|x86|arm64|amd64)$'
            $allWords = @([regex]::Matches($CMName.Trim(), $script:MecmTitleTokenPattern) | ForEach-Object { $_.Value })
            $words = @($allWords | Where-Object {
                    if (-not (Test-MecmQualifierWord $_)) { return $true }
                    foreach ($class in (Get-MecmTitleQualifier $_).Keys) { if ($titleQualifier.ContainsKey($class)) { return $true } }
                    return $false
                })
            if ($words.Count -eq 0) { $words = $allWords }
            $tokens = @([regex]::Matches($Title, $script:MecmTitleTokenPattern) | ForEach-Object { $_.Value })
            $next = 0
            $versionedAt = -1
            for ($i = 0; $i -lt $tokens.Count; $i++) {
                $token = $tokens[$i]
                # Words that are left over and hold only qualifiers stand after the dash part; the class check above compared their values.
                if ($token -eq '-' -and $next -gt 0 -and @($words | Select-Object -Skip $next | Where-Object { -not (Test-MecmQualifierWord $_) }).Count -eq 0) {
                    if ($i + 1 -ge $tokens.Count) { return $false }
                    if ((Test-MecmMatch $tokens[$i + 1] ('^(' + $script:MecmVersionPattern + '|\([^)]*\)|latest)$')) -or ((Test-MecmQualifierWord $tokens[$i + 1]) -and $tokens[$i + 1].IndexOfAny([char[]]'()') -lt 0)) { return $true }
                    # A release named by its month ("Microsoft Azure PowerShell - November 2026").
                    if ($i + 2 -lt $tokens.Count -and (Test-MecmMatch $tokens[$i + 1] $months) -and $tokens[$i + 2] -match '^20\d\d$') { return $true }
                    if ($versionedAt -ne $i - 1 -or $i + 3 -ge $tokens.Count) { return $false }
                    if ($tokens[$i + 1] -ine 'Windows' -or $tokens[$i + 2] -ine 'Server' -or $tokens[$i + 3] -ine 'Hosting') { return $false }
                    for ($k = $i + 4; $k -lt $tokens.Count; $k++) { if (-not (Test-MecmMatch $tokens[$k] $detail)) { return $false } }
                    return $true
                }
                if ($next -lt $words.Count) {
                    if ((Test-MecmQualifierWord $words[$next]) -and (Test-MecmQualifierWord $token)) {
                        if (Test-MecmQualifierEqual -Word $words[$next] -Token $token) { $next++; continue }
                    }
                    $continuation = if (Test-MecmMatch $words[$next] '\d$') { '(?<version>(\.\d+)+([-+_]\w+|\.[a-z_]\w*)*)?' } else { '' }
                    $wordMatch = [regex]::Match($token, ('^' + [regex]::Escape($words[$next]) + $continuation + $arch + '$'), $script:MecmRegexOptions)
                    if ($wordMatch.Success) {
                        $next++
                        if ($next -eq $words.Count -and $wordMatch.Groups['version'].Success) { $versionedAt = $i }
                        continue
                    }
                }
                if (Test-MecmMatch $token $detail) { continue }
                return $false
            }
            return ($next -eq $words.Count)
        }
        """;

    private static Dictionary<string, SortedSet<string>> Qualifiers(string text)
    {
        var classes = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (Match m in QualifierRegex().Matches(text))
        {
            var value = m.Value.ToLowerInvariant();
            var qualifierClass = value is "exe" or "msi" ? "method" : "arch";
            value = value switch { "amd64" or "64-bit" => "x64", "32-bit" => "x86", _ => value };
            if (!classes.TryGetValue(qualifierClass, out var set)) classes[qualifierClass] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(value);
        }
        return classes;
    }

    /// <summary>True when the word holds only qualifiers: "(x64)", "(EXE)", "(x86+x64)", "ARM64".</summary>
    private static bool IsQualifierWord(string word) =>
        QualifierRegex().IsMatch(word) && QualifierSeparatorRegex().Replace(QualifierRegex().Replace(word, ""), "").Length == 0;

    /// <summary>True when the token carries every qualifier class of the word with the same values.</summary>
    private static bool QualifierEqual(string word, string token)
    {
        var tokenQualifier = Qualifiers(token);
        foreach (var (qualifierClass, values) in Qualifiers(word))
            if (!tokenQualifier.TryGetValue(qualifierClass, out var other) || !other.SetEquals(values)) return false;
        return true;
    }

    private static List<string> Tokens(string text) => TokenRegex().Matches(text).Select(m => m.Value).ToList();

    /// <summary>The Get-CMApplication -Name wildcard that returns every title <see cref="Matches"/> can accept.</summary>
    public static string NamePattern(string cmName)
    {
        var words = Tokens(cmName.Trim());
        var kept = words.Where(w => !IsQualifierWord(w)).ToList();
        if (kept.Count == 0) kept = words;
        return string.Join("*", kept) + "*";
    }

    /// <summary>True when <paramref name="title"/> is a packaged title of <paramref name="cmName"/>.</summary>
    public static bool Matches(string? cmName, string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(cmName)) return false;
        var nameQualifier = Qualifiers(cmName);
        var titleQualifier = Qualifiers(title);
        foreach (var (qualifierClass, values) in nameQualifier)
            if (titleQualifier.TryGetValue(qualifierClass, out var other) && !other.SetEquals(values)) return false;

        var allWords = Tokens(cmName.Trim());
        var words = allWords.Where(w => !IsQualifierWord(w) || Qualifiers(w).Keys.Any(titleQualifier.ContainsKey)).ToList();
        if (words.Count == 0) words = allWords;

        var tokens = Tokens(title);
        var next = 0;
        var versionedAt = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            // Words that are left over and hold only qualifiers stand after the dash part; the class check above compared their values.
            if (token == "-" && next > 0 && words.Skip(next).All(IsQualifierWord))
            {
                if (i + 1 >= tokens.Count) return false;
                if (DashDetailRegex().IsMatch(tokens[i + 1]) || (IsQualifierWord(tokens[i + 1]) && tokens[i + 1].IndexOfAny(['(', ')']) < 0)) return true;
                // A release named by its month ("Microsoft Azure PowerShell - November 2026").
                if (i + 2 < tokens.Count && MonthRegex().IsMatch(tokens[i + 1]) && YearRegex().IsMatch(tokens[i + 2])) return true;
                return versionedAt == i - 1 && i + 3 < tokens.Count
                    && HostingWords.Select((w, k) => string.Equals(w, tokens[i + 1 + k], StringComparison.OrdinalIgnoreCase)).All(x => x)
                    && tokens.Skip(i + 4).All(t => DetailRegex().IsMatch(t));
            }
            if (next < words.Count)
            {
                var word = words[next];
                if (IsQualifierWord(word) && IsQualifierWord(token) && QualifierEqual(word, token)) { next++; continue; }
                var continuation = EndsInDigitRegex().IsMatch(word) ? @"(?<version>(\.\d+)+([-+_]\w+|\.[a-z_]\w*)*)?" : "";
                var match = Regex.Match(token, "^" + Regex.Escape(word) + continuation + ArchitectureSuffix + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (match.Success)
                {
                    next++;
                    if (next == words.Count && match.Groups["version"].Success) versionedAt = i;
                    continue;
                }
            }
            if (DetailRegex().IsMatch(token)) continue;
            return false;
        }
        return next == words.Count;
    }

    /// <summary>
    /// True when a title in <paramref name="titles"/> equals CMName ignoring case or passes
    /// <see cref="Matches"/>. Every title the rule accepts contains the first word of CMName,
    /// so other titles skip the per-title rule.
    /// </summary>
    public static bool IsManaged(string cmName, IEnumerable<string> titles)
    {
        if (string.IsNullOrWhiteSpace(cmName)) return false;
        var trimmed = cmName.Trim();
        var first = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        foreach (var title in titles)
        {
            if (string.IsNullOrWhiteSpace(title)) continue;
            if (string.Equals(trimmed, title.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            if (title.IndexOf(first, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (Matches(trimmed, title)) return true;
        }
        return false;
    }
}
