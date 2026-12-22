using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Pages;

public partial class PackagesViewModel
{
    private DiscoveryRunner? _discoveryRunner;
    private IDiscoveryPrompt? _discoveryPrompt;
    private CancellationTokenSource? _discoveryCts;
    private IAsyncRelayCommand? _discoverCommand;
    private IAsyncRelayCommand? _discoverAllCommand;

    [ObservableProperty] private bool _isDiscoverAvailable;
    [ObservableProperty] private string _discoverToolTip = "";

    /// <summary>The last line Discover reported: what it is doing, the result, or the error. The Settings page shows it under the two buttons, where the user clicked.</summary>
    [ObservableProperty] private string _discoverStatus = "";

    /// <summary>Settings, Discover not selected: the scan of the products that the Catalog hides and that the user did not dismiss.</summary>
    public IAsyncRelayCommand DiscoverCommand =>
        _discoverCommand ??= new AsyncRelayCommand(() => DiscoverAsync(false), () => CanRunOperation() && IsDiscoverAvailable && _discoveryRunner is not null);

    /// <summary>Settings, Discover all: the scan of every product, the dismissed ones too.</summary>
    public IAsyncRelayCommand DiscoverAllCommand =>
        _discoverAllCommand ??= new AsyncRelayCommand(() => DiscoverAsync(true), () => CanRunOperation() && IsDiscoverAvailable && _discoveryRunner is not null);

    /// <summary>
    /// The scan step of the setup checklist. It reads the hidden products, or every product when the Catalog hides none, because a scan of no
    /// product finds nothing. Every matched product is selected in the prompt; the user still chooses the button.
    /// </summary>
    public async Task RunChecklistDiscoveryAsync()
    {
        if (!IsDiscoverAvailable || !CanRunOperation()) return;
        var allProducts = (_settingsService.Load().HiddenApplications?.Length ?? 0) == 0;
        DiscoveryRunReport? report = null;
        _checklistReport = r => report = r;
        try { await DiscoverAsync(allProducts, preselect: true); }
        finally { _checklistReport = null; }
        // The checklist closes when this was its last step, so the status line keeps the result.
        if (report is { } done)
            StatusText = new DiscoveryScanRecord(DateTime.UtcNow, done.Matched, null, false).MatchedText + ". " + StatusText;
    }

    private Action<DiscoveryRunReport>? _checklistReport;
    private readonly DiscoveryScanStore _scanStore = new();

    /// <summary>Raised after Discover changed the hidden, enabled or dismissed lists in the stored settings.</summary>
    public event EventHandler? HiddenApplicationsChanged;

    private void InitializeDiscovery(ApplicationPackagerEngine.Services.IDiscoveryService discovery, IDiscoveryPrompt prompt)
    {
        _discoveryPrompt = prompt;
        _discoveryRunner = new DiscoveryRunner(
            discovery,
            _settingsService.Load,
            _settingsService.Save,
            ct => DiscoveryPackagerSource.LoadAsync(AddLogLineFromAnyThread, ct),
            DiscoveryRunner.ListCmSiteDrivesAsync,
            settingsUnreadable: () => _settingsService.IsFileUnreadable);
        _discoveryRunner.ResultHook = report =>
        {
            _checklistReport?.Invoke(report);
            _scanStore.Record(report);
        };
    }

    /// <summary>Settings, Test connection: the result or the error goes to the status under the buttons and to the log.</summary>
    public async Task TestDiscoveryConnectionAsync(AppSettings settings)
    {
        if (_discoveryRunner is null) return;
        DiscoverStatus = ApplicationPackagerEngine.Services.DiscoverySources.Parse(settings.DiscoverySource) == ApplicationPackagerEngine.Services.DiscoverySourceKind.AdminService
            ? "Testing the connection to the administration service..."
            : "Testing the connection to the site database...";
        var outcome = await _discoveryRunner.TestConnectionAsync(settings, CancellationToken.None);
        var text = outcome.Ok ? outcome.Message : DiscoveryRunner.LogPrefix + outcome.Message;
        DiscoverStatus = text;
        // The message of the outcome is a sentence of the app: a result, advice with codes, or the type of an exception and a fixed sentence (DiscoveryRunner).
        AddLogLine(DiscoveryRunner.LogPrefix + "test connection: " + outcome.Message);
    }

    /// <summary>The tip of Discover not selected: the cause while an operation runs or while Discover is not set up, otherwise what the button does.</summary>
    public string DiscoverNotSelectedToolTip => DiscoverButtonTip("Queries the products that you did not select in the Catalog or dismiss. It starts at once; the result shows below.");

    /// <summary>The tip of Discover all, with the same causes.</summary>
    public string DiscoverAllToolTip => DiscoverButtonTip("Queries every product, also those that you selected or dismissed. It starts at once; the result shows below.");

    private string DiscoverButtonTip(string whatItDoes) =>
        IsOperationRunning ? OperationRunningTip
        : !IsDiscoverAvailable ? "Needs setup before it queries. " + DiscoverToolTip.Replace(DiscoveryRunner.LogPrefix, "", StringComparison.Ordinal)
        : whatItDoes;

    private void RefreshDiscoverState(AppSettings settings)
    {
        (IsDiscoverAvailable, DiscoverToolTip) = DiscoveryRunner.Availability(settings);
        OnPropertyChanged(nameof(DiscoverNotSelectedToolTip));
        OnPropertyChanged(nameof(DiscoverAllToolTip));
        DiscoverCommand.NotifyCanExecuteChanged();
        DiscoverAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Stops a running discovery; the main window calls it while closing.</summary>
    public void StopDiscovery()
    {
        try { _discoveryCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private async Task DiscoverAsync(bool allProducts, bool preselect = false)
    {
        if (_discoveryRunner is null || _discoveryPrompt is null) return;
        if (!TryBeginOperation())
        {
            AddLogLine(DiscoveryRunner.LogPrefix + "skipped: another operation is running.");
            return;
        }
        DiscoverStatus = "";
        _discoveryCts = _operationCts;
        try
        {
            var choice = await _discoveryRunner.RunAsync(
                new ScanEndPrompt(this, _discoveryPrompt, preselect),
                AddLogLine,
                text => { StatusText = text; DiscoverStatus = text; },
                () => LoadPackagersCommand.ExecuteAsync(null),
                () => HiddenApplicationsChanged?.Invoke(this, EventArgs.Empty),
                _operationCts.Token,
                allProducts);
            if (_discoveryRunner.LastChoiceApplied) CheckDiscoveredRows(choice);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusText = DiscoveryRunner.LogPrefix + $"the action failed with an unexpected error ({SiteQueryFailure.SafeFailureLine(ex)}).";
            DiscoverStatus = StatusText;
            AddLogLine(StatusText);
        }
        finally
        {
            EndDiscoveryOperation();
            Checklist?.Refresh();
        }
    }

    /// <summary>The apps that the user enabled get a check mark in the grid, so the next check or Stage takes them with no further selection.</summary>
    private void CheckDiscoveredRows(ViewModels.Windows.DiscoveryChoice? choice)
    {
        if (choice?.Action is not (ViewModels.Windows.DiscoveryAction.EnableSelected or ViewModels.Windows.DiscoveryAction.EnableAll)) return;
        var ids = new HashSet<string>(choice.Ids, StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var row in Packagers)
            if (ids.Contains(row.Uid)) { row.IsSelected = true; count++; }
        if (count == 0) return;
        StatusText = $"{count} app(s) selected in the grid.";
        DiscoverStatus = StatusText;
        AddLogLine(DiscoveryRunner.LogPrefix + StatusText);
    }

    private void EndDiscoveryOperation()
    {
        if (_discoveryCts is null) return;
        _discoveryCts = null;
        IsOperationRunning = false;
        _operationCts?.Dispose();
        _operationCts = null;
    }

    /// <summary>
    /// Ends the operation before the prompt opens, so the Cancel button no longer shows while
    /// the prompt waits and the grid reload that follows a choice is not refused as busy.
    /// </summary>
    private sealed class ScanEndPrompt(PackagesViewModel owner, IDiscoveryPrompt inner, bool preselect) : IDiscoveryPrompt
    {
        public ViewModels.Windows.DiscoveryChoice Show(ViewModels.Windows.DiscoveryDialogViewModel viewModel)
        {
            owner.EndDiscoveryOperation();
            if (preselect)
                foreach (var row in viewModel.Rows) row.Selected = true;
            return inner.Show(viewModel);
        }
    }
}
