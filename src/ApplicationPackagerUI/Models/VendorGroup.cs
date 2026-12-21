namespace ApplicationPackagerUI.Models;

public partial class AppVisibilityItem : ObservableObject
{
    public string Uid { get; init; } = "";
    public string Application { get; init; } = "";
    public string Script { get; init; } = "";
    public bool IsJsonDefined { get; init; }

    [ObservableProperty] private bool _isVisible = true;

    [ObservableProperty] private bool _matchesSearch = true;

    public string TypeLabel => IsJsonDefined ? "JSON" : "PS1";

    public override string ToString() => Application;
}

public partial class VendorGroup : ObservableObject
{
    public string Vendor { get; init; } = "";
    public ObservableCollection<AppVisibilityItem> Apps { get; init; } = [];

    [ObservableProperty] private bool _isExpanded = true;

    /// <summary>True for a vendor with one application: the list shows that vendor as one row and not as a header over one row (Q-253).</summary>
    public bool IsSingle => Apps.Count == 1;

    /// <summary>The application of a vendor with one application; empty otherwise.</summary>
    public string SingleApplication => Apps.Count == 1 ? Apps[0].Application : "";

    /// <summary>The kind label of the application of a vendor with one application.</summary>
    public string SingleTypeLabel => Apps.Count == 1 ? Apps[0].TypeLabel : "";

    [ObservableProperty] private bool? _isAllVisible = true;

    [ObservableProperty] private bool _matchesSearch = true;

    public override string ToString() => Vendor;

    /// <summary>
    /// Recalculate the tri-state header checkbox from child states.
    /// </summary>
    public void UpdateGroupState()
    {
        var allVisible = Apps.All(a => a.IsVisible);
        var noneVisible = Apps.All(a => !a.IsVisible);
        IsAllVisible = allVisible ? true : noneVisible ? false : null;
    }
}
