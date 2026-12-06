using System.Windows;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;

namespace ApplicationPackagerUI.Controls;

/// <summary>The strip at the top of the window. The "Connections" button opens the Settings page.</summary>
public partial class ContextStrip
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(ContextStrip),
        new PropertyMetadata(false, (d, e) => ((ContextStrip)d).ApplyCompact((bool)e.NewValue)));

    private ContextStripViewModel? _listening;

    public ContextStrip()
    {
        InitializeComponent();
        // The view model is a singleton that every dialog strip shares. A strip listens only while it is loaded, so a closed dialog is not kept
        // alive by the view model and does not announce a result a second time.
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => StopListening();
        DataContextChanged += (_, _) => { if (IsLoaded) Listen(); };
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
    }

    private void Connections_Click(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.OpenConnections();
}
