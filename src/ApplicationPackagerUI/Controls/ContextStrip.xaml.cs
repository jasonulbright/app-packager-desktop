using System.Windows;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;

namespace ApplicationPackagerUI.Controls;

/// <summary>The strip at the top of the window. The "Connections" button opens the Settings page.</summary>
public partial class ContextStrip
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(ContextStrip),
        new PropertyMetadata(false, (d, e) => ((ContextStrip)d).ApplyCompact((bool)e.NewValue)));

    /// <summary>
    /// The width that the compact strip needs for everything but the host, in px: the padding, the site, the divider, and the three signals in
    /// their longest words ("ConfigMgr connection failed" with its button, "Intune not configured", "WSUS not configured"; measured 763 px). The host gets the
    /// width that is left, up to <see cref="MaximumHostWidth"/>; with less than <see cref="MinimumHostWidth"/> left it is hidden, and the tip of the
    /// site text names it. So the strip keeps its one line of 43 px in the narrowest dialog (900 px) and in a window that a small work area
    /// made narrower (800 px).
    /// </summary>
    public const double CompactRestWidth = 767;

    /// <summary>
    /// The same for the strip of the main window (51 px, no padding, with the button Connections; measured 850 px). In the main window the strip is the
    /// header of the navigation view: the pane of 216 px and the margin of 24 px at both sides take 264 px of the window, so the strip is the window
    /// width minus 264 px (936 px in the default window of 1200 px). The signals go to a second line when the strip is narrower than this value,
    /// that is in a window narrower than 1116 px.
    /// </summary>
    public const double MainRestWidth = 852;

    /// <summary>
    /// The least width at which a strip shows the host. The room of the host is the width of the strip, less <see cref="MainRestWidth"/> and the margin
    /// of the host (8 px): 76 px in the default window of 1200 px (strip 936 px), that is 20 px more than this value. The host shows whole when the
    /// room is as wide as its text, and trimmed with its tip when it is not. Below this width the host is hidden, and the tip of the site text names it.
    /// The tests measure the real main window at widths from 1170 px to 1600 px and with three host names, at the display scale of the test machine.
    /// </summary>
    public const double MinimumHostWidth = 56;

    /// <summary>The widest host text of any strip, in px. The rest of the text shows in the tip.</summary>
    public const double MaximumHostWidth = 360;

    private ContextStripViewModel? _listening;

    public ContextStrip()
    {
        InitializeComponent();
        // The view model is a singleton that every dialog strip shares. A strip listens only while it is loaded, so a closed dialog is not kept
        // alive by the view model and does not announce a result a second time.
        Loaded += (_, _) => { Track(this, true); Listen(); };
        Unloaded += (_, _) => { Track(this, false); StopListening(); };
        DataContextChanged += (_, _) => { if (IsLoaded) Listen(); };
        Strip.SizeChanged += (_, e) => { if (e.WidthChanged) FitHost(); };
    }

    private void Listen()
    {
        StopListening();
        if (DataContext is not ContextStripViewModel current) return;
        current.AnnouncedFor += Announce;
        _listening = current;
    }

    private void StopListening()
    {
        if (_listening is { } old) old.AnnouncedFor -= Announce;
        _listening = null;
    }

    private void Announce(object? origin, string message)
    {
        // The view model raises the event on the thread of the test, and the window of this strip is read below: a strip of another dispatcher says nothing.
        if (!Dispatcher.CheckAccess()) return;
        // Every strip that is loaded hears the view model, and the strip of the main window stays loaded behind a dialog. Only the strip whose
        // button was pressed says the result: the press can come from the mouse, the keyboard or a screen reader, with or without an active window.
        // When that strip has closed before the test ended (a dialog), the strip of the active window says it.
        if (ReferenceEquals(origin, ContextStripViewModel.ActiveStrip) ? !SaysForTheActiveWindow() : !ReferenceEquals(origin, this)) return;
        Announced?.Invoke(message);
        // A notification event reaches the screen reader without a move of the focus: the button keeps it.
        if (System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaiseNotificationEvent(System.Windows.Automation.AutomationNotificationKind.ActionCompleted,
                System.Windows.Automation.AutomationNotificationProcessing.ImportantMostRecent, message, "ConfigMgrConnectionTest");
    }

    // The strip that is loaded now, one for each window that shows one. A weak list: a strip that nobody holds is not kept alive by it.
    private static readonly List<WeakReference<ContextStrip>> LoadedStrips = [];

    private static void Track(ContextStrip strip, bool loaded)
    {
        lock (LoadedStrips)
        {
            LoadedStrips.RemoveAll(r => !r.TryGetTarget(out var other) || ReferenceEquals(other, strip));
            if (loaded) LoadedStrips.Add(new WeakReference<ContextStrip>(strip));
        }
    }

    // Only a strip of this thread counts: a strip on another dispatcher cannot be read here, and it cannot be in the window of this one.
    private static bool HasLoadedStrip(Window window)
    {
        lock (LoadedStrips)
            return LoadedStrips.Any(r => r.TryGetTarget(out var strip) && strip.Dispatcher.CheckAccess() && strip.IsLoaded && ReferenceEquals(Window.GetWindow(strip), window));
    }

    // The strip of the window that is active. The active window can be one that holds no strip (a file dialog, a window of another kind) and the
    // pressed strip can be gone: then the strip of the main window says it, as it does with no active window of the app.
    private bool SaysForTheActiveWindow()
    {
        if (Window.GetWindow(this) is not { } window) return false;
        var windows = Application.Current?.Windows.OfType<Window>().ToList() ?? [];
        var active = windows.FirstOrDefault(w => w.IsActive);
        var speaker = active is not null && HasLoadedStrip(active) ? active : Application.Current?.MainWindow;
        return ReferenceEquals(window, speaker);
    }

    /// <summary>Raised with the sentence that a screen reader says after the operator pressed "Test" and the test ended.</summary>
    public event Action<string>? Announced;

    /// <summary>The strip of a window of the app: 43 px high with 18 px at its sides, and no Connections button.</summary>
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    private int _lift;

    /// <summary>How far the texts of the strip stand above their place; the glyphs and the strip keep theirs.</summary>
    public int Lift
    {
        get => _lift;
        set
        {
            _lift = value;
            Resources["StripText"] = new System.Windows.Media.TranslateTransform(0, -value);
        }
    }

    private void ApplyCompact(bool compact)
    {
        // The strip of a dialog is one line of 43 px. The strip of the main window is 51 px or more: in a window too narrow for one line the
        // signals go to a second line and the strip grows with them, so nothing is cut off.
        Strip.Height = compact ? 43 : double.NaN;
        Strip.MinHeight = compact ? 43 : 51;
        Strip.Padding = new Thickness(compact ? 18 : 0, 0, compact ? 18 : 0, 0);
        btnConnections.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        FitHost();
    }

    private void FitHost()
    {
        // Before the first layout the strip has no width: the host shows at its widest and the first change of the width fits it.
        var room = double.IsNaN(Strip.ActualWidth) || Strip.ActualWidth <= 0
            ? MaximumHostWidth
            : Strip.ActualWidth - (Compact ? CompactRestWidth : MainRestWidth) - txtStripHost.Margin.Left;
        txtStripHost.MaxWidth = Math.Clamp(room, 0, MaximumHostWidth);
        txtStripHost.Visibility = room < MinimumHostWidth ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Connections_Click(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.OpenConnections();
}
