using System.ComponentModel;
using ApplicationPackagerEngine.Tests.MaintenanceWindows;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>A plan window that the operator force closed; the run ends before the window returns.</summary>
internal sealed class EndedRunDetachedDialogs : IChangePlanDialogs
{
    public ChangePlanOutcome Show(ChangePlan plan, ChangePlanRun run, ChangePlanRun? undo = null)
    {
        var dialog = new ChangePlanViewModel(plan, run, undo) { DestructiveAcknowledged = true, ExtraAcknowledged = true, SecondAcknowledged = true };
        ScriptedPlanDialogs.Wait(dialog.ConfirmCommand.ExecuteAsync(null));
        Assert.True(dialog.Outcome.Confirmed, "The plan did not run.");
        return new ChangePlanOutcome(true, new ChangePlanResult([], ChangePlanStop.Detached), null);
    }
}

/// <summary>Records each text that a status line shows, in the order of the writes.</summary>
internal sealed class StatusTexts
{
    private readonly List<string> _texts = [];

    public StatusTexts(INotifyPropertyChanged source, string property, Func<string> read) =>
        source.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == property)
                lock (_texts) _texts.Add(read());
        };

    /// <summary>The text of the background run shows before the text of the end and not again after it.</summary>
    public void AssertTheEndStays(string background, string endStart)
    {
        List<string> texts;
        lock (_texts) texts = [.. _texts];
        var all = string.Join(" | ", texts);
        var end = texts.FindIndex(t => t.StartsWith(endStart, StringComparison.Ordinal));
        Assert.True(end >= 0, all);
        var first = texts.IndexOf(background);
        Assert.True(first >= 0 && first < end, all);
        Assert.True(texts.LastIndexOf(background) < end, all);
    }
}
