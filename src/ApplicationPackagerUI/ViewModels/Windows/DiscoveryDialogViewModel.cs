using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerUI.ViewModels.Windows;

/// <summary>What the operator chose in the Discover unmanaged software prompt.</summary>
public enum DiscoveryAction
{
    NotNow,
    EnableSelected,
    EnableAll,
    Dismiss
}

/// <summary>The prompt's result: the action and the definition ids it applies to.</summary>
public sealed record DiscoveryChoice(DiscoveryAction Action, IReadOnlyList<string> Ids)
{
    public static DiscoveryChoice NotNow { get; } = new(DiscoveryAction.NotNow, []);
}

/// <summary>One discovered application in the prompt's checklist.</summary>
public sealed partial class DiscoveryCandidateRow : ObservableObject
{
    [ObservableProperty] private bool _selected;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Vendor { get; init; }

    /// <summary>Yes or No. Only Discover all shows the column.</summary>
    public string InGrid { get; init; } = "";

    /// <summary>Yes or No. Only Discover all shows the column.</summary>
    public string InConfigMgr { get; init; } = "";
}

/// <summary>
/// The Discover unmanaged software prompt: a checklist of applications with their
/// counts and four buttons. A button that needs a checked application and finds none keeps
/// the prompt open, changes nothing and says so on the note line.
/// </summary>
public sealed partial class DiscoveryDialogViewModel : ObservableObject
{
    public const string NothingCheckedToDismiss = "Select the apps to leave out of later discoveries. Nothing changed.";
    public const string NothingCheckedToEnable = "Select at least one app, or select Enable all.";

    public ObservableCollection<DiscoveryCandidateRow> Rows { get; }
    public string PromptText { get; }
    public string StatusText { get; }

    /// <summary>Discover all: every match, with its grid and ConfigMgr state. The prompt offers no dismissal then.</summary>
    public bool ShowStates { get; }

    public bool OffersDismiss => !ShowStates;

    public const string NotSelectedHelp = "Each app is hidden in Catalog on the App Packager page, has no ConfigMgr application, and shows in hardware inventory by name and version. Enabled apps join the App Packager grid, checked for the next action.";
    public const string AllHelp = "Each app matches a catalog definition and shows in hardware inventory. In grid shows whether the grid already lists the app. In ConfigMgr shows whether a current ConfigMgr application exists. Enabled apps are selected in the App Packager grid for the next action.";
    public string HelpText => ShowStates ? AllHelp : NotSelectedHelp;

    /// <summary>False when the status line only repeats the count that the prompt already shows.</summary>
    public bool HasStatus => StatusText.Length > 0;

    [ObservableProperty] private string _noteText = "";

    public bool HasNote => NoteText.Length > 0;
    partial void OnNoteTextChanged(string value) => OnPropertyChanged(nameof(HasNote));

    /// <summary>NotNow until a button closes the prompt with another action.</summary>
    public DiscoveryChoice Choice { get; private set; } = DiscoveryChoice.NotNow;

    /// <summary>Raised when a button settles the choice; the window closes on it.</summary>
    public event EventHandler? CloseRequested;

    /// <param name="hiddenIds">The definitions that the grid hides. A value shows the Discover all form of the prompt.</param>
    public DiscoveryDialogViewModel(IEnumerable<DiscoveryCandidate> candidates, string statusText, IReadOnlyCollection<string>? hiddenIds = null)
    {
        ShowStates = hiddenIds is not null;
        var hidden = new HashSet<string>(hiddenIds ?? [], StringComparer.OrdinalIgnoreCase);
        Rows = new ObservableCollection<DiscoveryCandidateRow>(candidates
            .OrderBy(c => c.CMName, StringComparer.OrdinalIgnoreCase)
            .Select(c => new DiscoveryCandidateRow
            {
                Id = c.Id,
                Name = string.IsNullOrWhiteSpace(c.Application) ? c.CMName : c.Application,
                Vendor = c.Vendor,
                InGrid = hidden.Contains(c.Id) ? "No" : "Yes",
                InConfigMgr = c.InConfigMgr ? "Yes" : "No"
            }));
        PromptText = ShowStates ? AllPromptFor(Rows.Count) : PromptFor(Rows.Count);
        StatusText = string.Equals(statusText, DiscoveredLine(Rows.Count), StringComparison.Ordinal) ? "" : statusText ?? "";
    }

    /// <summary>The plain count line of the scan: the prompt carries it already.</summary>
    private static string DiscoveredLine(int count) => $"Discovered {count} {(count == 1 ? "app" : "apps")}.";

    public static string PromptFor(int count) =>
        $"Discovered {count} {(count == 1 ? "app" : "apps")}. Enable console view?";

    public static string AllPromptFor(int count) =>
        $"Found {count} supported {(count == 1 ? "app" : "apps")} installed on devices. Enable console view?";

    [RelayCommand]
    private void EnableSelected() => Settle(DiscoveryAction.EnableSelected, CheckedIds(), NothingCheckedToEnable);

    [RelayCommand]
    private void EnableAll() => Settle(DiscoveryAction.EnableAll, Rows.Select(r => r.Id).ToList(), NothingCheckedToEnable);

    [RelayCommand]
    private void NotNow()
    {
        Choice = DiscoveryChoice.NotNow;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void DismissSelected() => Settle(DiscoveryAction.Dismiss, CheckedIds(), NothingCheckedToDismiss);

    [RelayCommand]
    private void ToggleChecked(object? item)
    {
        if (item is DiscoveryCandidateRow row) row.Selected = !row.Selected;
    }

    private List<string> CheckedIds() => Rows.Where(r => r.Selected).Select(r => r.Id).ToList();

    private void Settle(DiscoveryAction action, List<string> ids, string emptyNote)
    {
        if (ids.Count == 0)
        {
            NoteText = emptyNote;
            return;
        }
        NoteText = "";
        Choice = new DiscoveryChoice(action, ids);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
