using System.Runtime.CompilerServices;
using ApplicationPackagerEngine.Services.Logging;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Windows;

public enum ChangePlanStage
{
    Review,
    Running,
    Done,
    Undoing,
    Undone
}

/// <summary>
/// The change plan window: the list of changes, Confirm named for the action, an extra
/// check for a destructive plan, the result report and Undo when the plan declares one.
/// </summary>
public sealed partial class ChangePlanViewModel : ObservableObject
{
    public const string CancelledText = "The run was cancelled. Changes made before the cancel stay in place.";
    public const string DestructiveCheckText = "I understand that this change removes or replaces data in ConfigMgr.";
    public const string ForceCloseText = "The run has not stopped after the cancel. Close without waiting to leave it running; it may still be changing ConfigMgr.";
    public const string CancelledReason = "No result: the run was cancelled before this change reported.";
    public const string FailedReason = "No result: the run failed before this change reported.";
    public const string DetachedReason = "No result: the window was closed while the run was still working.";
    public const string UndoDeclinedText = "Undo was not confirmed. Nothing was changed. Undo is still available.";

    public static readonly TimeSpan DefaultForceCloseDelay = TimeSpan.FromSeconds(10);

    /// <summary>The longest Action text of the plans of every page; the Action column wraps it into whole words.</summary>
    public const string LongestAction = "Distribute and create Required deployment";

    /// <summary>The width of the Action column at which the longest word of every plan action fits on one line.</summary>
    public const double ActionColumnMinWidth = 120;

    /// <summary>
    /// The capability <see cref="ConfirmedChangePlan.Issue"/> requires. The constructor is
    /// private and the only instance is stored in a private field of this view model.
    /// </summary>
    internal sealed class IssueKey
    {
        private IssueKey() { }

        static IssueKey() => s_issueKey = new IssueKey();
    }

    private static IssueKey? s_issueKey;

    static ChangePlanViewModel() => RuntimeHelpers.RunClassConstructor(typeof(IssueKey).TypeHandle);

    private readonly ChangePlan _plan;
    private readonly ChangePlanRun _run;
    private readonly ChangePlanRun? _undo;
    private readonly TimeSpan _forceCloseDelay;
    private readonly IAppLog? _log;
    private ConfirmedChangePlan? _confirmed;
    private CancellationTokenSource? _cts;
    private ReportedItems? _reported;
    private bool _cancelRequested;

    public const string FailedText = "The run failed. The log has the details.";
    public const string LogArea = "Change plan";

    public ChangePlanViewModel(ChangePlan plan, ChangePlanRun run, ChangePlanRun? undo = null, TimeSpan? forceCloseDelay = null, IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(run);
        if (plan.HasUndo && undo is null) throw new ArgumentException("The plan declares an undo; pass the undo operation.", nameof(undo));
        if (!plan.HasUndo && undo is not null) throw new ArgumentException("The plan declares no undo.", nameof(undo));
        _plan = plan;
        _optionChosen = plan.OptionalChoice is not null && plan.OptionalChoiceOn;
        _run = run;
        _undo = undo;
        _forceCloseDelay = forceCloseDelay ?? DefaultForceCloseDelay;
        _log = log;
        Items = new ObservableCollection<ChangePlanItem>(plan.Items);
    }

    public string Title => _plan.Title;
    public string ConfirmText => _plan.ActionName;

    /// <summary>The Confirm button content; an underscore in the action name stays literal.</summary>
    public string ConfirmContent => _plan.ActionName.Replace("_", "__", StringComparison.Ordinal);

    public bool IsDestructive => _plan.IsDestructive;
    public bool HasExtraConfirmation => _plan.ExtraConfirmation is not null;
    public string ExtraConfirmationText => _plan.ExtraConfirmation ?? "";
    public bool HasOptionalChoice => _plan.OptionalChoice is not null;
    public string OptionalChoiceText => _plan.OptionalChoice ?? "";
    public bool HasSecondConfirmation => _plan.SecondConfirmation is not null;
    public string SecondConfirmationText => _plan.SecondConfirmation ?? "";
    public string DestructiveText => _plan.DestructiveConfirmation ?? DestructiveCheckText;
    public bool HasBody => _plan.Body is not null;
    public string BodyText => _plan.Body ?? "";
    public string BodyName => _plan.BodyName ?? "Text";
    public bool HasNotes => _plan.Notes.Count > 0;
    public string NotesText => string.Join(Environment.NewLine, _plan.Notes);
    public ObservableCollection<ChangePlanItem> Items { get; }
    public ObservableCollection<ChangePlanItemResult> ResultRows { get; } = [];

    public string SummaryText => (Items.Count == 1 ? "1 change" : $"{Items.Count} changes") + ". Review the list, then confirm.";

    public ChangePlanOutcome Outcome { get; private set; } = ChangePlanOutcome.NotConfirmed;

    /// <summary>True once the operator closed the window while a run ignored its cancel.</summary>
    public bool IsDetached { get; private set; }

    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _destructiveAcknowledged;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _extraAcknowledged;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _secondAcknowledged;

    /// <summary>The optional choice of the plan; it changes how the plan runs, not whether Confirm is available.</summary>
    [ObservableProperty] private bool _optionChosen;

    /// <summary>The last step a running change reported; empty when no run works.</summary>
    [ObservableProperty] private string _stepText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanClose), nameof(ShowPlan), nameof(ShowResult), nameof(ShowConfirm), nameof(ShowCancel), nameof(ShowUndo), nameof(ShowClose), nameof(DestructiveToolTip), nameof(ExtraToolTip), nameof(SecondToolTip), nameof(OptionToolTip))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(UndoCommand), nameof(CloseCommand))]
    private ChangePlanStage _stage = ChangePlanStage.Review;

    [ObservableProperty] private string _resultText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForceCloseCommand))]
    private bool _showForceClose;

    public bool IsBusy => Stage is ChangePlanStage.Running or ChangePlanStage.Undoing;
    public bool CanClose => !IsBusy || IsDetached;
    public bool ShowPlan => Stage == ChangePlanStage.Review;

    /// <summary>The tip of a confirmation box while the plan is not shown (a run or a result): the box is off then and the tip says why.</summary>
    public const string PlanNotShownTip = "Becomes available while you review the plan. It is off during a run and after it.";

    /// <summary>The tips of the four boxes. They change with the stage, because the boxes are off outside the review.</summary>
    public string DestructiveToolTip => ShowPlan ? "Confirms that you accept the destructive part of this change. The change cannot continue without it." : PlanNotShownTip;
    public string ExtraToolTip => ShowPlan ? "Confirms the extra check that this change needs before it runs." : PlanNotShownTip;
    public string SecondToolTip => ShowPlan ? "Confirms the second check that this change needs before it runs." : PlanNotShownTip;
    public string OptionToolTip => ShowPlan ? "Selects the optional step that this change offers. You can leave it cleared." : PlanNotShownTip;
    public bool ShowResult => Stage != ChangePlanStage.Review;
    public bool ShowConfirm => Stage is ChangePlanStage.Review or ChangePlanStage.Running;
    public bool ShowCancel => Stage is ChangePlanStage.Review or ChangePlanStage.Running or ChangePlanStage.Undoing;
    public bool ShowClose => Stage is ChangePlanStage.Done or ChangePlanStage.Undone;
    public bool ShowUndo => _plan.HasUndo && Outcome.Result?.UndoAvailable != false && (Stage is ChangePlanStage.Done or ChangePlanStage.Undoing or ChangePlanStage.Undone);

    private bool CanConfirm() => Stage == ChangePlanStage.Review && (!IsDestructive || DestructiveAcknowledged) && (!HasExtraConfirmation || ExtraAcknowledged)
        && (!HasSecondConfirmation || SecondAcknowledged);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        if (!CanConfirm()) return;
        _confirmed = ConfirmedChangePlan.Issue(s_issueKey!, _plan, DestructiveAcknowledged, ExtraAcknowledged, OptionChosen, SecondAcknowledged);
        Stage = ChangePlanStage.Running;
        ResultText = ChangesLine("Running", 0, PlanTotal);
        var result = await RunAsync(_run, "");
        if (IsDetached) return;
        Outcome = new ChangePlanOutcome(true, result, null);
        Stage = ChangePlanStage.Done;
    }

    private bool CanUndo() =>
        _undo is not null && _confirmed is not null && Stage == ChangePlanStage.Done && Outcome.Result is { UndoAvailable: not false } and ({ SucceededCount: > 0 } or { PartialCount: > 0 });

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (!CanUndo()) return;
        Stage = ChangePlanStage.Undoing;
        ResultText = ChangesLine("Undoing", 0, PlanTotal);
        var result = await RunAsync(_undo!, "Undo: ");
        if (IsDetached) return;
        if (result.Declined && Outcome.Result is { } done)
        {
            ResultRows.Clear();
            foreach (var row in done.Items) ResultRows.Add(row with { Message = SecretMask.Apply(row.Message) });
            ResultText = $"{done.Summary} {UndoDeclinedText}";
            Stage = ChangePlanStage.Done;
            return;
        }
        Outcome = Outcome with { UndoResult = result };
        Stage = ChangePlanStage.Undone;
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsBusy)
        {
            RequestCancel();
            return;
        }
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanCloseWindow() => ShowClose;

    [RelayCommand(CanExecute = nameof(CanCloseWindow))]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Asks a running operation to stop; the window stays open until it reports. When it
    /// has not reported after the force-close delay, <see cref="ShowForceClose"/> turns on.
    /// </summary>
    public void RequestCancel()
    {
        var cts = _cts;
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { return; }
        if (_cancelRequested) return;
        _cancelRequested = true;
        _ = OfferForceCloseAsync(cts);
    }

    private async Task OfferForceCloseAsync(CancellationTokenSource run)
    {
        await Task.Delay(_forceCloseDelay).ConfigureAwait(true);
        if (IsBusy && !IsDetached && ReferenceEquals(_cts, run)) ShowForceClose = true;
    }

    private bool CanForceClose() => ShowForceClose && IsBusy && !IsDetached;

    /// <summary>
    /// Closes the window without waiting for a run that ignores its cancel. The outcome
    /// keeps the items reported so far; the run's later result is never shown.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanForceClose))]
    private void ForceClose()
    {
        if (!CanForceClose()) return;
        var partial = Partial(_reported?.Snapshot() ?? [], ChangePlanStop.Detached, DetachedReason);
        Outcome = Stage == ChangePlanStage.Undoing
            ? Outcome with { UndoResult = partial }
            : new ChangePlanOutcome(true, partial, null);
        IsDetached = true;
        ShowForceClose = false;
        OnPropertyChanged(nameof(CanClose));
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task<ChangePlanResult> RunAsync(ChangePlanRun operation, string prefix)
    {
        var cts = new CancellationTokenSource();
        var context = SynchronizationContext.Current;
        ReportedItems? reported = null;
        var verb = prefix.Length == 0 ? "Running" : "Undoing";
        reported = new ReportedItems(text =>
        {
            if (context is null) StepText = text;
            else context.Post(_ => { if (ReferenceEquals(_reported, reported) && _cts is not null) StepText = text; }, null);
        }, count =>
        {
            // The line of the run counts the changes that reported: "Running: 2 of 5 changes done."
            if (context is null) ResultText = ChangesLine(verb, count, PlanTotal);
            else context.Post(_ => { if (ReferenceEquals(_reported, reported) && _cts is not null) ResultText = ChangesLine(verb, count, PlanTotal); }, null);
        });
        _cts = cts;
        _reported = reported;
        _cancelRequested = false;
        ShowForceClose = false;
        ResultRows.Clear();
        ChangePlanResult result;
        string text;
        try
        {
            result = await operation(_confirmed!, reported, cts.Token);
            text = result.Summary;
        }
        catch (OperationCanceledException)
        {
            result = Partial(reported.Snapshot(), ChangePlanStop.Cancelled, CancelledReason);
            text = ChangesCancelledLine(reported.Snapshot().Count, PlanTotal) + " " + CancelledText + ReportedBefore(reported.Snapshot(), "cancel");
        }
        catch (Exception ex)
        {
            _log?.Error(LogArea, $"{prefix}{_plan.LogName ?? "A change plan"} failed: {SecretMask.Apply(ex.ToString())}");
            result = Partial(reported.Snapshot(), ChangePlanStop.Failed, FailedReason);
            text = FailedText + ReportedBefore(reported.Snapshot(), "failure");
        }
        finally
        {
            _cts = null;
            ShowForceClose = false;
            StepText = "";
            cts.Dispose();
        }

        if (!IsDetached)
        {
            foreach (var row in result.Items) ResultRows.Add(row with { Message = SecretMask.Apply(row.Message) });
            ResultText = prefix + text;
        }
        return result;
    }

    private int PlanTotal => (_confirmed?.Plan ?? _plan).Items.Count;

    /// <summary>The line of a run that counts its changes: "Running: 2 of 5 changes done."</summary>
    public static string ChangesLine(string verb, int done, int total) =>
        ApplicationPackagerEngine.Models.RunProgress.Running(verb, done, total) + $" {(total == 1 ? "change" : "changes")} done.";

    /// <summary>The line of a cancelled run: "Cancelled: 2 of 5 changes done."</summary>
    public static string ChangesCancelledLine(int done, int total) =>
        $"Cancelled: {done} of {total} {(total == 1 ? "change" : "changes")} done.";

    private static string ReportedBefore(IReadOnlyList<ChangePlanItemResult> reported, string what)
    {
        if (reported.Count == 0) return "";
        var changed = reported.Count(r => r.Succeeded);
        return $" Before the {what}: {changed} changed, {reported.Count - changed} failed.";
    }

    /// <summary>The reported outcomes, then every plan item without one as failed with the reason.</summary>
    private ChangePlanResult Partial(IReadOnlyList<ChangePlanItemResult> reported, ChangePlanStop stop, string reason)
    {
        var unmatched = reported.Select(r => r.Item).ToList();
        var rows = new List<ChangePlanItemResult>(reported);
        foreach (var item in (_confirmed?.Plan ?? _plan).Items)
        {
            var index = unmatched.IndexOf(item);
            if (index >= 0) unmatched.RemoveAt(index);
            else rows.Add(new ChangePlanItemResult(item, false, reason));
        }
        return new ChangePlanResult(rows.AsReadOnly(), stop);
    }

    // Unlike Progress<T>, a report is stored on the reporting thread before Report returns,
    // so an outcome reported just before a throw is never lost to a pending post.
    private sealed class ReportedItems(Action<string> step, Action<int> counted) : IProgress<ChangePlanItemResult>
    {
        private readonly List<ChangePlanItemResult> _items = [];

        public void Report(ChangePlanItemResult value)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Interim)
            {
                step(SecretMask.Apply(value.Message));
                return;
            }
            int count;
            lock (_items) { _items.Add(value); count = _items.Count; }
            counted(count);
        }

        public IReadOnlyList<ChangePlanItemResult> Snapshot()
        {
            lock (_items) return _items.ToArray();
        }
    }
}
