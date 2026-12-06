using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Compares the version a site or the history holds (A) with the version a vendor
/// reports (B). A build or pre-release suffix after '+' or '-', a pre-release word after a
/// space ("2.5 beta", "2.5 RC1") with what follows it, and a trailing channel word ("140.17.0esr") are dropped, a fifth number is dropped, and a bare number such
/// as "31" reads as 31.0. Every part B carries is compared and a part A lacks counts as
/// zero, so "8.9.8.1" after "8.9.8" is an update. Parts A carries beyond B are not
/// compared: an MSI that appends an internal build number ("26.2.2.2") equals the
/// vendor's "26.2.2". Earlier forms of a version (<see cref="EarlierVersionForms"/>) are put in the form of the other side first.
/// </summary>
public static partial class VersionCompare
{
    [GeneratedRegex(@"[+-].*$")]
    private static partial Regex Suffix();

    [GeneratedRegex(@"\s+(alpha|beta|preview|rc)(?![A-Za-z]).*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpacedPreReleaseWord();

    [GeneratedRegex(@"[A-Za-z]+$")]
    private static partial Regex ChannelWord();

    [GeneratedRegex(@"-(?!(x64|x86|amd64|arm64|bit)(?![A-Za-z]))[A-Za-z]|\s(alpha|beta|preview|rc)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PreReleaseMarker();

    [GeneratedRegex(@"^((\d+\.){3}\d+)\..*$")]
    private static partial Regex BeyondFourParts();

    [GeneratedRegex(@"^(\d+)$")]
    private static partial Regex BareNumber();

    /// <summary>A version string <see cref="VersionNumber"/> reads, or the input unchanged when it is not one.</summary>
    public static string Normalize(string? value)
    {
        var text = Suffix().Replace((value ?? "").Trim(), "");
        text = SpacedPreReleaseWord().Replace(text, "");
        text = ChannelWord().Replace(text, "").TrimEnd();
        text = BeyondFourParts().Replace(text, "$1");
        return BareNumber().Replace(text, "$1.0");
    }

    /// <summary>-1, 0 or 1. Either side unparsable compares as equal.</summary>
    public static int Compare(string? a, string? b) => Compare(a, b, strict: false);

    /// <summary>
    /// -1, 0 or 1 over all four parts of both sides, for two versions from the same
    /// vendor feed. Either side unparsable compares as equal.
    /// </summary>
    public static int CompareStrict(string? a, string? b) => Compare(a, b, strict: true);

    private static int Compare(string? a, string? b, bool strict)
    {
        (a, b) = EarlierVersionForms.Align(a, b);
        if (Comparable(a) is not { } va || Comparable(b) is not { } vb) return 0;

        var count = strict ? 4 : vb.Count;
        for (var i = 0; i < count; i++)
        {
            if (va[i] < vb[i]) return -1;
            if (va[i] > vb[i]) return 1;
        }
        return 0;
    }

    /// <summary>
    /// True when the text names a pre-release: a suffix after '-' that is no architecture ("1.2.3-beta"), or alpha, beta, preview or rc
    /// after a space ("1.2.3 beta"). The same rule as the ranking of the PowerShell app.
    /// </summary>
    public static bool IsPreRelease(string? value) => PreReleaseMarker().IsMatch((value ?? "").Trim());

    /// <summary>
    /// <see cref="CompareStrict"/> for the lookup of the old application: at the same numbers a pre-release ("2.5 beta") is older than
    /// its release ("2.5"), so it does not compare as equal to it. Either side unparsable compares as equal.
    /// </summary>
    public static int CompareSupersedence(string? a, string? b)
    {
        var order = CompareStrict(a, b);
        if (order != 0 || Comparable(a) is null || Comparable(b) is null) return order;
        var preA = IsPreRelease(a);
        var preB = IsPreRelease(b);
        return preA == preB ? 0 : preA ? -1 : 1;
    }

    /// <summary>The four parts of <see cref="Normalize"/>, a missing part as zero; null when the value is no version.</summary>
    public static VersionNumber? Comparable(string? value) => VersionNumber.TryParse(Normalize(value));

    /// <summary>
    /// ConvertTo-ComparableVersion, the same reading as <see cref="Comparable"/> for a Windows PowerShell 5.1 query. It
    /// returns <see cref="VersionNumber.SortKey"/>, because [version] refuses a number above Int32.MaxValue; a value that
    /// is no version reads as 0.0.0.0, below every version.
    /// </summary>
    public const string PowerShellFunction = """
        function ConvertTo-ComparableVersion {
            param([AllowEmptyString()][string]$Value)
            $text = ([string]$Value).Trim() -replace '[+-].*$', ''
            $text = $text -replace '(?i)\s+(alpha|beta|preview|rc)(?![A-Za-z]).*$', ''
            $text = ($text -replace '[A-Za-z]+$', '').TrimEnd()
            $text = $text -replace '^((\d+\.){3}\d+)\..*$', '$1'
            $text = $text -replace '^(\d+)$', '$1.0'
            $parts = @($text.Split('.') | ForEach-Object { $_.Trim() })
            if ($parts.Count -lt 2 -or $parts.Count -gt 4 -or @($parts | Where-Object { $_ -notmatch '^[0-9]+$' }).Count -gt 0) { $parts = @('0', '0') }
            $keys = foreach ($i in 0..3) {
                $digits = $(if ($i -lt $parts.Count) { $parts[$i].TrimStart('0') } else { '' })
                if (-not $digits) { $digits = '0' }
                '{0:d5}:{1}' -f $digits.Length, $digits
            }
            return ($keys -join '.')
        }
        """;

    /// <summary>True when the value as it stands is a version once a bare number is padded.</summary>
    public static bool IsVersion(string? value) => VersionNumber.TryParse(BareNumber().Replace((value ?? "").Trim(), "$1.0")) is not null;
}
