using System.Globalization;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// A site or a publish record can hold a shorter or differently written form of a version than the one a definition records now:
/// a Microsoft 365 Apps build without "16.0.", a product version with a four-digit year where the installer writes two digits,
/// a JDK release with "+build", an installer build number alone, or a Python installer version ("3.15.3150.0" for Python 3.15.3). Without the same form on both sides the major numbers
/// are compared with each other and the result is wrong. The version comparison and the choice of the newest ConfigMgr or
/// WSUS version both read the forms through this class; <see cref="PowerShellFunction"/> is the same reading for Windows
/// PowerShell.
/// </summary>
public static partial class EarlierVersionForms
{
    private const string OfficeBuildPattern = @"^\d{4,5}\.\d{4,5}$";
    private const string OfficeFullPattern = @"^16\.0\.\d{4,5}\.\d{4,5}$";
    private const string LongYearPattern = @"^20(\d\d)(\.\d+\.\d{3,}\.\d+)$";
    private const string ShortYearPattern = @"^([23]\d)\.\d+\.\d{3,}\.\d+$";
    private const string JdkReleasePattern = @"^(\d+)\.\d+\.\d+(?:\.\d+)?\+\d+$";
    private const string FourPartsPattern = @"^(\d+)\.\d+\.\d+\.\d+$";
    /// <summary>
    /// The version of the Python installer and of its Add or Remove Programs entries: the third number is micro * 1000 + 150
    /// (the release level of a final release times 10, plus the serial 0), and the fourth number is 0. python.exe reports "3.15.3".
    /// A micro number has one or two digits. The text of another product with the same shape ("10.0.150.0" and a vendor "10.0.9") reads as the
    /// Python form too, because the compare does not know the product; this is the one known limit of the rule.
    /// </summary>
    private const string PythonInstallerPattern = @"^(\d+\.\d+)\.(\d{0,2})150\.0$";
    private const string ThreePartsPattern = @"^(\d+\.\d+)\.\d+$";
    private const string BuildNumberPattern = @"^\d{4,9}$";
    private const string FullWithBuildPattern = @"^(\d{1,3}\.\d+)\.(\d{4,9})\.(\d+)$";
    /// <summary>How far apart the years of a long and a short form of one product can be.</summary>
    private const string YearSpanText = "3";
    private static readonly int YearSpan = int.Parse(YearSpanText, CultureInfo.InvariantCulture);

    [GeneratedRegex(OfficeBuildPattern)]
    private static partial Regex OfficeBuild();

    [GeneratedRegex(OfficeFullPattern)]
    private static partial Regex OfficeFull();

    [GeneratedRegex(LongYearPattern)]
    private static partial Regex LongYear();

    [GeneratedRegex(ShortYearPattern)]
    private static partial Regex ShortYear();

    [GeneratedRegex(JdkReleasePattern)]
    private static partial Regex JdkRelease();

    [GeneratedRegex(FourPartsPattern)]
    private static partial Regex FourParts();

    [GeneratedRegex(PythonInstallerPattern)]
    private static partial Regex PythonInstaller();

    [GeneratedRegex(ThreePartsPattern)]
    private static partial Regex ThreeParts();

    [GeneratedRegex(BuildNumberPattern)]
    private static partial Regex BuildNumberAlone();

    [GeneratedRegex(FullWithBuildPattern)]
    private static partial Regex FullWithBuild();

    /// <summary>The two values in one form. Values that need no change are returned as they are.</summary>
    public static (string A, string B) Align(string? a, string? b)
    {
        var left = (a ?? "").Trim();
        var right = (b ?? "").Trim();
        return (Rewrite(left, right), Rewrite(right, left));
    }

    /// <summary>
    /// <paramref name="value"/> in the newest form that any of <paramref name="others"/> shows, for ranking the versions of one
    /// application. A build number alone takes the release of the nearest build that is not lower, else of the highest build.
    /// </summary>
    public static string Canonical(string? value, IEnumerable<string?> others)
    {
        var text = (value ?? "").Trim();
        var set = others.Select(o => (o ?? "").Trim()).ToList();
        if (BuildNumberAlone().IsMatch(text))
        {
            var releases = set.Select(o => (Text: o, Match: FullWithBuild().Match(o))).Where(r => r.Match.Success)
                .Select(r => (r.Text, Build: long.Parse(r.Match.Groups[2].Value, CultureInfo.InvariantCulture)))
                .OrderBy(r => r.Build).ThenBy(r => r.Text, StringComparer.Ordinal).ToList();
            if (releases.Count == 0) return text;
            var build = long.Parse(text, CultureInfo.InvariantCulture);
            var near = releases.FirstOrDefault(r => r.Build >= build);
            return Rewrite(text, near.Text ?? releases[^1].Text);
        }
        foreach (var other in set)
        {
            var rewritten = Rewrite(text, other);
            if (rewritten != text) return rewritten;
        }
        return text;
    }

    private static string Rewrite(string value, string other)
    {
        if (OfficeBuild().IsMatch(value) && OfficeFull().IsMatch(other)) return "16.0." + value;

        var year = LongYear().Match(value);
        if (year.Success && ShortYear().Match(other) is { Success: true } two
            && Math.Abs(int.Parse(year.Groups[1].Value, CultureInfo.InvariantCulture) - int.Parse(two.Groups[1].Value, CultureInfo.InvariantCulture)) <= YearSpan)
            return year.Groups[1].Value + year.Groups[2].Value;

        var jdk = JdkRelease().Match(value);
        if (jdk.Success && FourParts().Match(other) is { Success: true } four && four.Groups[1].Value == jdk.Groups[1].Value)
            return ScraperRegistry.JdkMsiVersion(value);

        var python = PythonInstaller().Match(value);
        if (python.Success && ThreeParts().Match(other) is { Success: true } three && three.Groups[1].Value == python.Groups[1].Value)
            return $"{python.Groups[1].Value}.{(python.Groups[2].Value.Length == 0 ? "0" : python.Groups[2].Value)}";

        if (BuildNumberAlone().IsMatch(value) && FullWithBuild().Match(other) is { Success: true } full)
            return $"{full.Groups[1].Value}.{value}.{(value == full.Groups[2].Value ? full.Groups[3].Value : "0")}";

        return value;
    }

    /// <summary>ConvertTo-CanonicalVersion, the same reading as <see cref="Canonical"/> for a Windows PowerShell 5.1 query.</summary>
    public const string PowerShellFunction = $$"""
        function ConvertTo-JdkMsiVersion {
            param([string]$Value)
            if ($Value -notmatch '{{ScraperRegistry.JdkMsiPattern}}') { return $Value }
            $core = $Matches[1]
            $patch = [long]0
            if ($Matches[2]) { $patch = [long]$Matches[2] }
            $build = [long]$Matches[3]
            if ($build -ge 100000000) {
                $patch += [long][math]::Floor($build / 100000000)
                $build = $build % 100000000
            }
            return '{0}.{1}' -f $core, ($patch * 10000 + $build)
        }
        function ConvertTo-PairedVersion {
            param([string]$Value, [string]$Other)
            if ($Value -match '{{OfficeBuildPattern}}' -and $Other -match '{{OfficeFullPattern}}') { return '16.0.' + $Value }
            if ($Value -match '{{LongYearPattern}}') {
                $year = $Matches[1]
                $rest = $Matches[2]
                if ($Other -match '{{ShortYearPattern}}' -and [math]::Abs([int]$year - [int]$Matches[1]) -le {{YearSpanText}}) { return $year + $rest }
            }
            if ($Value -match '{{JdkReleasePattern}}') {
                $major = $Matches[1]
                if ($Other -match '{{FourPartsPattern}}' -and $Matches[1] -eq $major) { return ConvertTo-JdkMsiVersion $Value }
            }
            if ($Value -match '{{PythonInstallerPattern}}') {
                $release = $Matches[1]
                $micro = $Matches[2]
                if ($micro -eq '') { $micro = '0' }
                if ($Other -match '{{ThreePartsPattern}}' -and $Matches[1] -eq $release) { return '{0}.{1}' -f $release, $micro }
            }
            if ($Value -match '{{BuildNumberPattern}}' -and $Other -match '{{FullWithBuildPattern}}') {
                $last = '0'
                if ($Matches[2] -eq $Value) { $last = $Matches[3] }
                return '{0}.{1}.{2}' -f $Matches[1], $Value, $last
            }
            return $Value
        }
        function ConvertTo-CanonicalVersion {
            param([AllowEmptyString()][string]$Value, [AllowEmptyString()][string[]]$Others)
            $text = ([string]$Value).Trim()
            $set = @($Others | ForEach-Object { ([string]$_).Trim() })
            if ($text -match '{{BuildNumberPattern}}') {
                $releases = @($set | Where-Object { $_ -match '{{FullWithBuildPattern}}' } |
                    Sort-Object @{ Expression = { [long]($_ -split '\.')[2] } }, @{ Expression = { $_ } })
                if ($releases.Count -eq 0) { return $text }
                $near = @($releases | Where-Object { [long]($_ -split '\.')[2] -ge [long]$text })
                $chosen = if ($near.Count -gt 0) { $near[0] } else { $releases[$releases.Count - 1] }
                return ConvertTo-PairedVersion $text $chosen
            }
            foreach ($other in $set) {
                $paired = ConvertTo-PairedVersion $text $other
                if ($paired -cne $text) { return $paired }
            }
            return $text
        }
        """;
}
