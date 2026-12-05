using System.Globalization;
using System.Numerics;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The four numbers of a version, a missing number as zero. The text is read as System.Version reads it (two to four
/// numbers separated by dots), but a number can be of any size: a date and time stamp such as "1.0.20261204001" is above
/// Int32.MaxValue, which System.Version refuses.
/// </summary>
public sealed class VersionNumber : IComparable<VersionNumber>, IComparable, IEquatable<VersionNumber>
{
    private readonly BigInteger[] _parts;

    private VersionNumber(BigInteger[] parts, int count)
    {
        _parts = parts;
        Count = count;
    }

    /// <summary>How many numbers the text carries: two, three or four.</summary>
    public int Count { get; }

    /// <summary>The number at <paramref name="index"/>, 0 to 3.</summary>
    public BigInteger this[int index] => _parts[index];

    public static VersionNumber? TryParse(string? text)
    {
        var split = (text ?? "").Split('.');
        if (split.Length is < 2 or > 4) return null;
        var parts = new BigInteger[4];
        for (var i = 0; i < split.Length; i++)
        {
            var part = split[i].Trim();
            if (part.Length == 0 || !part.All(char.IsAsciiDigit)) return null;
            parts[i] = BigInteger.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        return new VersionNumber(parts, split.Length);
    }

    /// <summary>
    /// A text whose ordinal order is the version order: each number with its digit count in front. ConvertTo-ComparableVersion
    /// of <see cref="VersionCompare.PowerShellFunction"/> writes the same text.
    /// </summary>
    public string SortKey => string.Join('.', _parts.Select(p =>
    {
        var digits = p.ToString(CultureInfo.InvariantCulture);
        return digits.Length.ToString("D5", CultureInfo.InvariantCulture) + ":" + digits;
    }));

    public int CompareTo(VersionNumber? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < 4; i++)
        {
            var order = _parts[i].CompareTo(other._parts[i]);
            if (order != 0) return Math.Sign(order);
        }
        return 0;
    }

    public int CompareTo(object? obj) => obj is null or VersionNumber ? CompareTo((VersionNumber?)obj)
        : throw new ArgumentException("The value is not a VersionNumber.", nameof(obj));

    public bool Equals(VersionNumber? other) => other is not null && CompareTo(other) == 0;

    public override bool Equals(object? obj) => Equals(obj as VersionNumber);

    public override int GetHashCode() => HashCode.Combine(_parts[0], _parts[1], _parts[2], _parts[3]);

    public override string ToString() => string.Join('.', _parts.Select(p => p.ToString(CultureInfo.InvariantCulture)));
}
