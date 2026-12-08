using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Tokens resolved at stage time beyond {version} and {ProductCode}:
/// parts of the staged version, the payload's own ProductVersion, the
/// compiled-script DisplayVersion, and values read from ZIP entry names.
/// Text without one of these tokens is returned unchanged.
/// </summary>
public sealed partial class StageTokens
{
    public const string ProductVersionToken = "{ProductVersion}";
    public const string ProductNameToken = "{ProductName}";
    public const string HeaderDisplayVersionToken = "{HeaderDisplayVersion}";
    public const string BundleIdToken = "{BundleId}";
    public const string FeedBuildToken = "{FeedBuild}";
    public const string NumericVersionToken = "{version_numeric}";
    /// <summary>The staged version with its last dotted number raised by one: 8.0.31 for 8.0.30.</summary>
    public const string NextPatchVersionToken = "{version_next_patch}";

    /// <summary>The staged display version the version-part tokens read.</summary>
    public string Version { get; init; } = "";

    /// <summary>MSI ProductVersion, or the EXE version-resource ProductVersion.</summary>
    public string? ProductVersion { get; init; }

    /// <summary>MSI ProductName.</summary>
    public string? ProductName { get; init; }

    /// <summary>DisplayVersion the NSIS or Inno Setup script registers.</summary>
    public string? HeaderDisplayVersion { get; init; }

    /// <summary>Bundle id of a WiX Burn installer, braced, as its .wixburn header names it.</summary>
    public string? BundleId { get; init; }

    /// <summary>Build number the version feed publishes for the staged version.</summary>
    public string? FeedBuild { get; init; }

    /// <summary>Values read from ZIP entry names, by token name.</summary>
    public IReadOnlyDictionary<string, string> Zip { get; init; } = new Dictionary<string, string>();

    [GeneratedRegex(@"\{version_parts:(\d)\}", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPartsToken();

    [GeneratedRegex(@"\{version_part:(\d)\}", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPartToken();

    [GeneratedRegex(@"\{version_parts_joined:(\d)\}", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPartsJoinedToken();

    [GeneratedRegex(@"^\d+(\.\d+)*")]
    private static partial Regex NumericPrefix();

    [GeneratedRegex(@"\{zip:([A-Za-z0-9_]+)\}")]
    private static partial Regex ZipToken();

    /// <summary>
    /// Resolves only the version-part tokens. Each one is computed from
    /// <paramref name="version"/>: {version_parts:N} is the first N dotted
    /// parts with missing parts as 0, {version_parts_joined:N} the same parts
    /// without the dots, {version_part:N} the Nth part.
    /// </summary>
    public static string? ApplyVersionParts(string? text, string version)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // {version_numeric} is the leading dotted number: a packaging suffix
        // ("2026.10.1-2") is no part of the version the product reports.
        if (text.Contains(NumericVersionToken, StringComparison.OrdinalIgnoreCase))
        {
            var numeric = NumericPrefix().Match(version);
            if (!numeric.Success)
                throw new InvalidOperationException($"Version '{version}' has no dotted number for {NumericVersionToken}.");
            text = text.Replace(NumericVersionToken, numeric.Value, StringComparison.OrdinalIgnoreCase);
        }

        if (text.Contains(NextPatchVersionToken, StringComparison.OrdinalIgnoreCase))
        {
            var numbers = version.Split('.');
            if (!numbers.All(p => int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)))
                throw new InvalidOperationException($"Version '{version}' is not a dotted number, so {NextPatchVersionToken} has no value.");
            numbers[^1] = (int.Parse(numbers[^1], System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            text = text.Replace(NextPatchVersionToken, string.Join(".", numbers), StringComparison.OrdinalIgnoreCase);
        }

        if (!text.Contains("{version_part", StringComparison.OrdinalIgnoreCase))
            return text;

        var parts = version.Split('.');
        text = VersionPartsToken().Replace(text, m =>
        {
            var count = int.Parse(m.Groups[1].Value);
            if (count < 1) throw new InvalidOperationException($"{m.Value} needs a count of 1 or more.");
            return string.Join(".", Enumerable.Range(0, count).Select(i => i < parts.Length ? parts[i] : "0"));
        });
        text = VersionPartsJoinedToken().Replace(text, m =>
        {
            var count = int.Parse(m.Groups[1].Value);
            if (count < 1) throw new InvalidOperationException($"{m.Value} needs a count of 1 or more.");
            return string.Concat(Enumerable.Range(0, count).Select(i => i < parts.Length ? parts[i] : "0"));
        });
        return VersionPartToken().Replace(text, m =>
        {
            var index = int.Parse(m.Groups[1].Value);
            if (index < 1 || index > parts.Length || parts[index - 1].Length == 0)
                throw new InvalidOperationException($"Version '{version}' has no part {index} for {m.Value}.");
            return parts[index - 1];
        });
    }

    /// <summary>Resolves every token this class owns. An unavailable value refuses the stage.</summary>
    public string? Apply(string? text)
    {
        text = ApplyVersionParts(text, Version);
        if (string.IsNullOrEmpty(text) || !text.Contains('{')) return text;

        if (text.Contains(ProductVersionToken, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(ProductVersion))
                throw new InvalidOperationException("The definition uses {ProductVersion}, but the payload carries no ProductVersion.");
            text = text.Replace(ProductVersionToken, ProductVersion, StringComparison.OrdinalIgnoreCase);
        }

        if (text.Contains(ProductNameToken, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(ProductName))
                throw new InvalidOperationException("The definition uses {ProductName}, but the payload carries no MSI ProductName.");
            text = text.Replace(ProductNameToken, ProductName, StringComparison.OrdinalIgnoreCase);
        }

        // A DisplayVersion the script computes at run time, or one that is not
        // a version, falls back to the staged version.
        if (text.Contains(HeaderDisplayVersionToken, StringComparison.OrdinalIgnoreCase))
        {
            var header = System.Version.TryParse(HeaderDisplayVersion ?? "", out _) ? HeaderDisplayVersion! : Version;
            text = text.Replace(HeaderDisplayVersionToken, header, StringComparison.OrdinalIgnoreCase);
        }

        if (text.Contains(BundleIdToken, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(BundleId))
                throw new InvalidOperationException("The definition uses {BundleId}, but the installer carries no WiX Burn bundle id.");
            text = text.Replace(BundleIdToken, BundleId, StringComparison.OrdinalIgnoreCase);
        }

        if (text.Contains(FeedBuildToken, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(FeedBuild))
                throw new InvalidOperationException("The definition uses {FeedBuild}, but the version feed gave no build number for the staged version.");
            text = text.Replace(FeedBuildToken, FeedBuild, StringComparison.OrdinalIgnoreCase);
        }

        return ZipToken().Replace(text, m => Zip.TryGetValue(m.Groups[1].Value, out var value)
            ? value
            : throw new InvalidOperationException($"No ZIP entry token named '{m.Groups[1].Value}' was read for {m.Value}."));
    }

    [GeneratedRegex(@"\{version_part(?:s|s_joined)?:\d\}|\{version_numeric\}", RegexOptions.IgnoreCase)]
    private static partial Regex VersionTextToken();

    [GeneratedRegex(@"(?<![\w.])v?\d+(?:\.\d+)+(?![\w.])")]
    private static partial Regex DottedNumber();

    /// <summary>
    /// The version texts that the fixed name <paramref name="appName"/> carries besides the staged version: the payload ProductVersion,
    /// the first parts of the version ({version_parts:2} is "9.2" for 9.2.1491), and a dotted number of the MSI ProductName that starts
    /// the staged version or the ProductVersion or is started by one of them ("KeePass 2.62" for 2.62.0). The title of the application keeps
    /// them, so the supersedence key has to leave them out. Null when the name carries none.
    /// </summary>
    public string[]? NameVersions(string? appName, string resolvedName)
    {
        if (string.IsNullOrWhiteSpace(appName)) return null;
        var found = new List<string>();
        if (appName.Contains(ProductVersionToken, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(ProductVersion))
            found.Add(ProductVersion!);
        foreach (System.Text.RegularExpressions.Match m in VersionTextToken().Matches(appName))
        {
            try { if (ApplyVersionParts(m.Value, Version) is { Length: > 0 } text) found.Add(text); }
            catch (InvalidOperationException) { }
        }
        if (appName.Contains(ProductNameToken, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(ProductName))
            foreach (System.Text.RegularExpressions.Match m in DottedNumber().Matches(ProductName!))
            {
                var number = m.Value.TrimStart('v', 'V');
                if (SameLine(number, Version) || (!string.IsNullOrWhiteSpace(ProductVersion) && SameLine(number, ProductVersion!))) found.Add(number);
            }
        var result = found.Where(v => v.Length > 0 && resolvedName.Contains(v, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return result.Length == 0 ? null : result;
    }

    /// <summary>True when one dotted number starts the other, on whole parts: 4.4.0 and 4.4.0.0, 9.2 and 9.2.1491, not 9.2 and 9.21.</summary>
    private static bool SameLine(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        var shared = Math.Min(x.Length, y.Length);
        return shared >= 2 && x.Take(shared).SequenceEqual(y.Take(shared), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A copy of a detection config with every owned token resolved in its text fields.</summary>
    public DetectionConfig Apply(DetectionConfig det) => Rewrite(det, Apply);

    /// <summary>A copy of a detection config with only the version-part tokens resolved.</summary>
    public static DetectionConfig ApplyVersionParts(DetectionConfig det, string version) =>
        Rewrite(det, text => ApplyVersionParts(text, version));

    private static DetectionConfig Rewrite(DetectionConfig det, Func<string?, string?> apply) => new()
    {
        Type = det.Type,
        RegistryHive = det.RegistryHive,
        RegistryKeyTemplate = apply(det.RegistryKeyTemplate),
        ValueName = det.ValueName,
        Operator = det.Operator,
        FilePath = apply(det.FilePath),
        FileName = apply(det.FileName),
        PropertyType = det.PropertyType,
        Is64Bit = det.Is64Bit,
        ExpectedValue = apply(det.ExpectedValue),
        ScriptLanguage = det.ScriptLanguage,
        ScriptText = apply(det.ScriptText),
        Connector = det.Connector,
        Clauses = det.Clauses?.Select(c => Rewrite(c, apply)).ToArray(),
        GroupSizes = det.GroupSizes,
        ArpEntry = det.ArpEntry?.With(apply)
    };

    /// <summary>True when any detection text field carries a token this class owns.</summary>
    public static bool HasTokens(DetectionConfig det)
    {
        static bool Has(string? s) => s is not null
            && (s.Contains("{version_part", StringComparison.OrdinalIgnoreCase)
                || s.Contains(NextPatchVersionToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains(NumericVersionToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains(BundleIdToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains(FeedBuildToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains(ProductVersionToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains(HeaderDisplayVersionToken, StringComparison.OrdinalIgnoreCase)
                || s.Contains("{zip:", StringComparison.Ordinal));
        return Has(det.RegistryKeyTemplate) || Has(det.FilePath) || Has(det.FileName)
            || Has(det.ExpectedValue) || Has(det.ScriptText)
            || Has(det.ArpEntry?.Version) || Has(det.ArpEntry?.DisplayName)
            || Has(det.ArpEntry?.DisplayNamePrefix) || Has(det.ArpEntry?.DisplayNameSuffix)
            || det.Clauses?.Any(HasTokens) == true;
    }
}
