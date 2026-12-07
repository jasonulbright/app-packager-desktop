using System.Collections.ObjectModel;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Windows;

/// <summary>
/// One system of the strip as the view draws it: the text, the glyph, the state key for the color and the reason as a tooltip. The ConfigMgr
/// item can also test the connection (<see cref="CanTest"/>): the view then draws it as a button that runs <see cref="TestCommand"/>.
/// The strip updates an item in place, so the button keeps the keyboard focus while a test runs.
/// </summary>
public sealed partial class StripSystemItem : ObservableObject
{
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _glyph;
    [ObservableProperty] private string _stateKey;
    [ObservableProperty] private string _toolTip;
    [ObservableProperty] private bool _canTest;
    [ObservableProperty] private System.Windows.Input.ICommand? _testCommand;
    [ObservableProperty] private string _automationName;

    public StripSystemItem(string text, string glyph, string stateKey, string toolTip,
        bool canTest = false, System.Windows.Input.ICommand? testCommand = null, string automationName = "")
    {
        _text = text;
        _glyph = glyph;
        _stateKey = stateKey;
        _toolTip = toolTip;
        _canTest = canTest;
        _testCommand = testCommand;
        _automationName = automationName;
    }

    /// <summary>Takes the values of another item.</summary>
    public void Update(StripSystemItem other)
    {
        Text = other.Text;
        Glyph = other.Glyph;
        StateKey = other.StateKey;
        ToolTip = other.ToolTip;
        CanTest = other.CanTest;
        TestCommand = other.TestCommand;
        AutomationName = other.AutomationName;
    }

    // A screen reader reads the text of the item as the name of the list entry.
    public override string ToString() => Text;
}

/// <summary>
/// The context strip at the top of every page (overhaul V1, phase 2): the site, the SMS Provider host and the state of ConfigMgr, Intune and WSUS.
/// Text only: no box here edits the site code or the host (SiteFooterTests). It follows <see cref="SiteStateService"/>.
/// </summary>
public partial class ContextStripViewModel : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SiteTip))] private string _siteText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SiteTip))] private string _hostText = "";

    /// <summary>The tip of the site text: the site and the host, whole. The strip can hide or trim the host in a narrow window.</summary>
    public string SiteTip => SiteText + ", " + HostText;
    [ObservableProperty] private string _automationName = "";

    public ObservableCollection<StripSystemItem> Systems { get; } = [];

    /// <summary>Raised on the UI thread with the result of a test that the operator started, for a screen reader.</summary>
    public event Action<string>? Announced;

    /// <summary>The same result with the origin of the press (the strip whose button was pressed, or null). A strip says only its own.</summary>
    public event Action<object?, string>? AnnouncedFor;

    private readonly System.Windows.Input.ICommand? _testCommand;
    private string _siteCode = "";
    private readonly SiteStateService? _state;

    public ContextStripViewModel() { }

    /// <param name="state">The shared state of the site and the systems.</param>
    /// <param name="reconnector">Runs the ConfigMgr connection test. Without it the ConfigMgr item is text only.</param>
    public ContextStripViewModel(SiteStateService state, ConfigMgrReconnector? reconnector = null)
    {
        // A second press while a test runs is ignored by the reconnector; the command stays enabled so the button keeps the keyboard focus.
        _state = state;
        if (reconnector is not null)
            // The parameter is the strip whose button was pressed: only that strip says the result.
            _testCommand = new AsyncRelayCommand<object?>(async origin =>
            {
                // A press says the result only when a test ran, or when the press waited for the test that ran already. Two presses that wait for
                // the same test say it once, and the strip of the latest press says it: that is the strip the operator is at now, for example the strip
                // of a dialog that opened over the main window after the first press.
                var number = await reconnector.RunTestNowAsync(test => NotePress(test, origin));
                if (number > 0 && Announcement(state.Current) is { } message && TakeAnnouncement(number, out var target))
                {
                    Announced?.Invoke(message);
                    AnnouncedFor?.Invoke(target, message);
                }
            }, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        Apply(state.Current);
        // The service raises Changed on any thread; the strip is redrawn on the UI thread.
        state.Changed += () =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess()) Apply(state.Current);
            else dispatcher.BeginInvoke(() => Apply(state.Current));
        };
    }

    /// <summary>
    /// The target of a result for which no strip of a press is left (every strip that was pressed has closed): the strip of the window that is
    /// active says it, or, when no window is active, the strip of the main window.
    /// </summary>
    public static readonly object ActiveStrip = new();

    private readonly object _announcedGate = new();
    private int _announcedTest;
    // The presses of each test, oldest first. A press is a weak reference to its strip (null for a press that did not come from a strip): the
    // view model is a singleton and must not keep a strip, that is a dialog that closed, alive until the next announcement.
    private readonly Dictionary<int, List<WeakReference<object>?>> _pressOf = [];

    // A press starts or joins a test: its strip becomes the one that says the result of that test. The latest press that is still there wins.
    private void NotePress(int test, object? origin)
    {
        lock (_announcedGate)
        {
            if (!_pressOf.TryGetValue(test, out var presses)) _pressOf[test] = presses = [];
            presses.Add(origin is null ? null : new WeakReference<object>(origin));
        }
    }

    // True once for each test number. The target is the strip of the latest press of that test that is loaded; ActiveStrip when there is none.
    private bool TakeAnnouncement(int test, out object? target)
    {
        lock (_announcedGate)
        {
            target = ActiveStrip;
            if (_pressOf.TryGetValue(test, out var presses))
                for (var i = presses.Count - 1; i >= 0; i--)
                {
                    // A press that did not come from a strip: nobody speaks, as before.
                    if (presses[i] is null) { target = null; break; }
                    // A strip of another dispatcher cannot be read here (IsLoaded needs the thread of the strip): it is not the one that speaks.
                    if (presses[i]!.TryGetTarget(out var strip) && (strip is not System.Windows.FrameworkElement element || (element.Dispatcher.CheckAccess() && element.IsLoaded))) { target = strip; break; }
                }
            foreach (var old in _pressOf.Keys.Where(k => k <= test).ToList()) _pressOf.Remove(old);
            if (_announcedTest == test) return false;
            _announcedTest = test;
            return true;
        }
    }

    /// <summary>The sentence for a screen reader after a test: the state, and the reason when there is one. Null while a test runs.</summary>
    private static string? Announcement(ContextStripState state)
    {
        var system = state.For(OneClickDestinations.ConfigMgr);
        if (system.State is SystemState.Testing or SystemState.Off or SystemState.NotConfigured) return null;
        var reason = system.Reason.Trim();
        return reason.Length == 0 ? system.Text + "." : $"{system.Text}. {(reason.EndsWith('.') ? reason : reason + ".")}";
    }

    public static SymbolRegular GlyphOf(SystemState state) => state switch
    {
        SystemState.Off => SymbolRegular.Circle24,
        SystemState.NotConfigured => SymbolRegular.Warning24,
        SystemState.Failed => SymbolRegular.DismissCircle24,
        SystemState.Testing => SymbolRegular.ArrowSync24,
        _ => SymbolRegular.CheckmarkCircle24
    };

    // ConfigMgr has a connection test: configured and not yet tested reads "not verified", as the mock writes it.
    private StripSystemItem? Item(SystemStatus system)
    {
        if (system.Name != OneClickDestinations.ConfigMgr) return null;
        var testable = _testCommand is not null && system.State is SystemState.Ready or SystemState.Connected or SystemState.Failed or SystemState.Testing;
        var reason = system.Reason.Length > 0 ? system.Reason.TrimEnd('.') + ". " : "";
        // A failure that no wait cures is not retried by the app, so the tip does not promise it.
        var retries = _state?.ConfigMgrFailurePermanent != true;
        if (system.State == SystemState.Ready)
        {
            if (!testable) return new StripSystemItem(system.Name + " not verified", "warning", "Unverified", reason.Length > 0 ? reason : "The connection to the site is not tested yet.");
            // Not verified after a proven connection was lost (reason set): the app tests again in the background.
            var tip = reason.Length > 0
                ? $"Tests the connection to site {_siteCode} again. The last query of the site failed. {reason}The app also tests again in the background."
                : $"Tests the connection to site {_siteCode} through the SMS Provider. The connection is not tested yet.";
            return Testable(system.Name + " not verified", "warning", "Unverified", tip);
        }
        if (!testable) return null;
        var text = system.State switch
        {
            SystemState.Connected => $"Tests the connection to site {_siteCode} again. The last test succeeded.",
            SystemState.Testing => $"Tests the connection to site {_siteCode}. A test is running now.",
            _ => $"Tests the connection to site {_siteCode} again. The last test failed. " + reason
                 + (retries ? "The app also tests again in the background." : "The app does not test again until the settings change.")
        };
        return Testable(system.Text, IconOf(system.State), system.State.ToString(), text);
    }

    private StripSystemItem Testable(string text, string glyph, string stateKey, string tip) =>
        new(text, glyph, stateKey, tip, true, _testCommand, "Test ConfigMgr connection");

    /// <summary>The glyph of the icon font for a state, as the mock draws it: a clock for off, a check for a system that is on.</summary>
    public static string IconOf(SystemState state) => state switch
    {
        SystemState.Off => "clock",
        SystemState.NotConfigured => "warning",
        SystemState.Failed => "error_circle",
        SystemState.Testing => "arrow_sync",
        _ => "checkmark_circle"
    };

    public void Apply(ContextStripState state)
    {
        SiteText = state.SiteText;
        HostText = state.HostText;
        AutomationName = state.AutomationName;
        _siteCode = state.SiteCode;
        var items = state.Systems.Select(system => Item(system) ?? new StripSystemItem(system.Text, IconOf(system.State), system.State.ToString(),
            system.Reason.Length > 0 ? system.Reason : system.Text)).ToList();
        if (Systems.Count == items.Count)
        {
            // In place: a control that the operator focused is not made again.
            for (var i = 0; i < items.Count; i++) Systems[i].Update(items[i]);
            return;
        }
        Systems.Clear();
        foreach (var item in items) Systems.Add(item);
    }
}
