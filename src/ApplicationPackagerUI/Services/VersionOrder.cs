using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The order of version texts in lists and grid columns: by number as <see cref="VersionCompare"/> reads them, so "3.7.4"
/// comes before "3.15.2". A text that is no version comes first; equal versions follow the natural order of the text, and a pre-release ("2.5 beta") comes before its release ("2.5").
/// </summary>
public sealed class VersionOrder : IComparer<string?>
{
    public static VersionOrder Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        var versionX = VersionCompare.Comparable(x);
        var versionY = VersionCompare.Comparable(y);
        var order = Comparer<VersionNumber?>.Default.Compare(versionX, versionY);
        if (order == 0 && versionX is not null && versionY is not null && VersionCompare.IsPreRelease(x) != VersionCompare.IsPreRelease(y))
            return VersionCompare.IsPreRelease(x) ? -1 : 1;
        return order != 0 ? order : NaturalNameComparer.Instance.Compare(x ?? "", y ?? "");
    }
}

/// <summary>The sort member of a version column.</summary>
public readonly record struct VersionSortKey(string Text) : IComparable<VersionSortKey>, IComparable
{
    public int CompareTo(VersionSortKey other) => VersionOrder.Instance.Compare(Text, other.Text);

    public int CompareTo(object? obj) => obj is VersionSortKey other ? CompareTo(other) : 1;
}
