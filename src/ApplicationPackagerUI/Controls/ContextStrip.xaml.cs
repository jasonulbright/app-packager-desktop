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

    /// <summary>The same for the strip of the main window (51 px, no padding, with the button Connections; measured 850 px), whose least width is 900 px.</summary>
    public const double MainRestWidth = 852;

    /// <summary>The least width at which a strip shows the host.</summary>
    public const double MinimumHostWidth = 40;

    /// <summary>The widest host text of any strip, in px. The rest of the text shows in the tip.</summary>
    public const double MaximumHostWidth = 360;

    private ContextStripViewModel? _listening;
    private bool _pressed;

    public ContextStrip()
    {
        InitializeComponent();
        // The view model is a singleton that every dialog strip shares. A strip listens only while it is loaded, so a closed dialog is not kept
        // alive by the view model and does not announce a result a second time.
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => StopListening();
        DataContextChanged += (_, _) => { if (IsLoaded) Listen(); };
        Strip.SizeChanged += (_, e) => { if (e.WidthChanged) FitHost(); };
        // A press of the test button of this strip, by the mouse, a key or UI Automation, marks the strip: it says the result.
        AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is System.Windows.Controls.Button b && System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "btnContextTestConnection")
                _pressed = true;
        }));
    }

    private void Listen()
    {
        StopListening();
        if (DataContext is not ContextStripViewModel current) return;
        current.Announced += Announce;
        _listening = current;
    }

    private void StopListening()
    {
        if (_listening is { } old) old.Announced -= Announce;
        _listening = null;
    }

    private void Announce(string message)
    {
        // Every strip that is loaded hears the view model, and the strip of the main window stays loaded behind a dialog. Only the strip whose
        // button was pressed says the result, once: the press can come from the mouse, the keyboard or a screen reader, with or without an active window.
        if (!_pressed) return;
        _pressed = false;
        Announced?.Invoke(message);
        // A notification event reaches the screen reader without a move of the focus: the button keeps it.
        if (System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaiseNotificationEvent(System.Windows.Automation.AutomationNotificationKind.ActionCompleted,
                System.Windows.Automation.AutomationNotificationProcessing.ImportantMostRecent, message, "ConfigMgrConnectionTest");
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
        Strip.Height = compact ? 43 : 51;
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
