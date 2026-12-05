using System.Globalization;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Checks every Version rule of a staged detection against the payload. A rule value that Windows cannot compare, or that is
/// greater than the version the payload installs, is never true: the deployment reinstalls for ever. The same is so for a
/// GreaterThan rule whose value equals that version. Where the rule reads the version of the payload itself (the DisplayVersion
/// of the MSI product, or a file of a Microsoft 365 Apps build) the value is replaced by the payload version, and a
/// GreaterThan operator by GreaterEquals. Anywhere else a value that is no version refuses the stage. A file inside another payload
/// carries its own version, which the stage cannot read, so such a value is not compared with the payload.
/// </summary>
public static partial class DetectionVersionGuard
{
    [GeneratedRegex(@"^\d+(\.\d+){0,3}$")]
    private static partial Regex Dotted();

    /// <param name="productCode">The ProductCode of an MSI payload; null for any other payload.</param>
    /// <param name="payloadVersion">The version the payload installs: the MSI ProductVersion, or the Microsoft 365 Apps build.</param>
    /// <param name="payloadOwnsFiles">True when the files a File rule names carry the payload version.</param>
    public static StageDetection Apply(StageDetection detection, string? productCode, string? payloadVersion,
        Action<string>? onProgress = null, bool payloadOwnsFiles = false)
    {
        if (detection.Type.Equals("Compound", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var clause in detection.Clauses ?? [])
                Apply(clause, productCode, payloadVersion, onProgress, payloadOwnsFiles);
            return detection;
        }

        var isFile = detection.Type.Equals("File", StringComparison.OrdinalIgnoreCase);
        if (!isFile && !detection.Type.Equals("RegistryKeyValue", StringComparison.OrdinalIgnoreCase)) return detection;
        if (!"Version".Equals(detection.PropertyType, StringComparison.OrdinalIgnoreCase)) return detection;
        var op = string.IsNullOrWhiteSpace(detection.Operator) ? "IsEquals" : detection.Operator;
        // A rule that asks for an older version is true below its value.
        if (op.StartsWith("Less", StringComparison.OrdinalIgnoreCase) || op.Equals("NotEquals", StringComparison.OrdinalIgnoreCase)) return detection;

        var readsPayload = isFile
            ? payloadOwnsFiles
            : !string.IsNullOrWhiteSpace(productCode)
              && string.Equals(detection.ValueName, "DisplayVersion", StringComparison.OrdinalIgnoreCase)
              && (detection.RegistryKeyRelative ?? "").EndsWith("\\" + productCode, StringComparison.OrdinalIgnoreCase);

        var value = Comparable(detection.ExpectedValue);
        var payload = readsPayload ? Comparable(payloadVersion) : null;
        var rule = isFile ? $"{detection.FilePath}\\{detection.FileName}" : $"{detection.RegistryKeyRelative}\\{detection.ValueName}";

        if (payload is not null)
        {
            var greaterThan = op.Equals("GreaterThan", StringComparison.OrdinalIgnoreCase);
            var neverTrue = value is null || value > payload || (greaterThan && value == payload)
                || (op.Equals("IsEquals", StringComparison.OrdinalIgnoreCase) && value != payload);
            if (!neverTrue) return detection;
            onProgress?.Invoke($"Detection version corrected: '{(greaterThan ? "GreaterThan " : "")}{detection.ExpectedValue}' is never true for this payload; the rule compares {(greaterThan ? "GreaterEquals " : "")}the payload version {payloadVersion!.Trim()}.");
            if (greaterThan) detection.Operator = "GreaterEquals";
            detection.ExpectedValue = payloadVersion!.Trim();
            return detection;
        }

        if (value is null)
            throw new InvalidOperationException(
                $"The detection rule for {rule} compares the version '{detection.ExpectedValue}', which Windows cannot compare " +
                "(a version is up to four numbers separated by dots). Correct the version source or Detection.ExpectedValue of the definition.");
        return detection;
    }

    /// <summary>The four parts of a dotted number, a missing part as zero; null for any other text.</summary>
    private static Version? Comparable(string? text)
    {
        var trimmed = (text ?? "").Trim();
        if (!Dotted().IsMatch(trimmed)) return null;
        var parts = new int[4];
        var split = trimmed.Split('.');
        for (var i = 0; i < split.Length; i++)
            if (!int.TryParse(split[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i])) return null;
        return new Version(parts[0], parts[1], parts[2], parts[3]);
    }
}
