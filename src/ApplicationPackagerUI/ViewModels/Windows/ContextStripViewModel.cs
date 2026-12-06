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
    [ObservableProperty] private string _siteText = "";
    [ObservableProperty] private string _hostText = "";
    [ObservableProperty] private string _automationName = "";

    public ObservableCollection<StripSystemItem> Systems { get; } = [];

    private readonly System.Windows.Input.ICommand? _testCommand;
    private string _siteCode = "";

    public ContextStripViewModel() { }

    /// <param name="state">The shared state of the site and the systems.</param>
    /// <param name="reconnector">Runs the ConfigMgr connection test. Without it the ConfigMgr item is text only.</param>
    public ContextStripViewModel(SiteStateService state, ConfigMgrReconnector? reconnector = null)
    {
        // A second press while a test runs is ignored by the reconnector; the command stays enabled so the button keeps the keyboard focus.
        if (reconnector is not null)
            _testCommand = new AsyncRelayCommand(reconnector.TestNowAsync, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        Apply(state.Current);
        // The service raises Changed on any thread; the strip is redrawn on the UI thread.
        state.Changed += () =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess()) Apply(state.Current);
            else dispatcher.BeginInvoke(() => Apply(state.Current));
        };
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
        if (system.Name != ApplicationPackagerEngine.Models.OneClickDestinations.ConfigMgr) return null;
        var testable = _testCommand is not null && system.State is SystemState.Ready or SystemState.Connected or SystemState.Failed or SystemState.Testing;
        if (system.State == SystemState.Ready)
            return testable
                ? Testable(system.Name + " not verified", "warning", "Unverified",
                    $"Tests the connection to site {_siteCode} through the SMS Provider. The connection is not tested yet.")
                : new StripSystemItem(system.Name + " not verified", "warning", "Unverified", "The connection to the site is not tested yet.");
        if (!testable) return null;
        var tip = system.State switch
        {
            SystemState.Connected => $"Tests the connection to site {_siteCode} again. The last test succeeded.",
            SystemState.Testing => $"Tests the connection to site {_siteCode}. A test is running now.",
            _ => $"Tests the connection to site {_siteCode} again. The last test failed. "
                 + (system.Reason.Length > 0 ? system.Reason.TrimEnd('.') + ". " : "")
                 + "The app also tests again in the background."
        };
        return Testable(system.Text, IconOf(system.State), system.State.ToString(), tip);
    }

    private StripSystemItem Testable(string text, string glyph, string stateKey, string tip) =>
        new(text, glyph, stateKey, tip, true, _testCommand, text + ", test connection");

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
