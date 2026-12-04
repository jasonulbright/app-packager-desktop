using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// A site or a publish record can hold a shorter or differently written form of a version than the one a definition records now:
/// a Microsoft 365 Apps build without "16.0.", a product version with a four-digit year where the installer writes two digits,
/// a JDK release with "+build", or an installer build number alone. Without the same form on both sides the major numbers
/// are compared with each other and the result is wrong.
/// </summary>
public static partial class EarlierVersionForms
{
    [GeneratedRegex(@"^\d{4,5}\.\d{4,5}$")]
    private static partial Regex OfficeBuild();

    [GeneratedRegex(@"^16\.0\.\d{4,5}\.\d{4,5}$")]
    private static partial Regex OfficeFull();

    [GeneratedRegex(@"^20(\d\d)((?:\.\d+){3})$")]
    private static partial Regex LongYear();

    [GeneratedRegex(@"^(\d\d)(?:\.\d+){3}$")]
    private static partial Regex ShortYear();

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)(?:\.\d+)?\+\d+$")]
    private static partial Regex JdkRelease();

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)\.\d+$")]
    private static partial Regex FourParts();

    [GeneratedRegex(@"^\d{4,9}$")]
    private static partial Regex BuildNumberAlone();

    [GeneratedRegex(@"^(\d{1,3}\.\d+)\.(\d+)\.(\d+)$")]
    private static partial Regex FullWithBuild();

    /// <summary>The two values in one form. Values that need no change are returned as they are.</summary>
    public static (string A, string B) Align(string? a, string? b)
    {
        var left = (a ?? "").Trim();
        var right = (b ?? "").Trim();
        return (Rewrite(left, right), Rewrite(right, left));
    }

    private static string Rewrite(string value, string other)
    {
        if (OfficeBuild().IsMatch(value) && OfficeFull().IsMatch(other)) return "16.0." + value;

        var year = LongYear().Match(value);
        if (year.Success && ShortYear().Match(other) is { Success: true } two && two.Groups[1].Value == year.Groups[1].Value)
            return year.Groups[1].Value + year.Groups[2].Value;

        var jdk = JdkRelease().Match(value);
        if (jdk.Success && FourParts().Match(other) is { Success: true } four && four.Groups[1].Value == jdk.Groups[1].Value)
            return ScraperRegistry.JdkMsiVersion(value);

        if (BuildNumberAlone().IsMatch(value) && FullWithBuild().Match(other) is { Success: true } full)
            return $"{full.Groups[1].Value}.{value}.{(value == full.Groups[2].Value ? full.Groups[3].Value : "0")}";

        return value;
    }
}
