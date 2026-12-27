using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The stored theme for the running application: the resource dictionaries, and the
/// backdrop and dark-mode frame of every open window, at startup and on each Settings save.
/// </summary>
public static class ThemeApplier
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    // A change from one contrast theme to another leaves SystemParameters.HighContrast at true and raises no event of WPF; Windows reports it as a
    // change of a user preference. The work waits until the application is idle, when WPF has read the new system colors.
    static ThemeApplier() => SystemEvents.UserPreferenceChanged += (_, e) =>
    {
        if (e.Category is UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color or UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
            Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ApplyContrastSelection(SystemParameters.HighContrast));
    };

    /// <summary>Dark or Light for a stored theme name; null for any other value, which leaves the current theme.</summary>
    public static ApplicationTheme? Resolve(string? stored) => stored?.Trim() switch
    {
        var s when string.Equals(s, nameof(ApplicationTheme.Dark), StringComparison.OrdinalIgnoreCase) => ApplicationTheme.Dark,
        var s when string.Equals(s, nameof(ApplicationTheme.Light), StringComparison.OrdinalIgnoreCase) => ApplicationTheme.Light,
        _ => null
    };

    /// <summary>Applies the theme a stored name selects; any other value changes nothing.</summary>
    public static void Apply(string? stored)
    {
        if (Resolve(stored) is { } theme) Apply(theme);
    }

    /// <summary>
    /// The window material of every theme: a solid surface. Mica takes its color from the wallpaper, so the text contrast and the
    /// page look change from one computer to the next. The windows declare the same material in their markup: a change of the
    /// material while a window loads makes WPF throw.
    /// </summary>
    public const WindowBackdropType Backdrop = WindowBackdropType.None;

    /// <summary>The resource path of the brand palette file of a theme.</summary>
    public static string PalettePath(ApplicationTheme theme) => $"/ApplicationPackagerUI;component/Views/Styles/Palette.{theme}.xaml";

    /// <summary>
    /// Puts the palette of the theme in the application resources, in place of the palette of the other theme, and gives
    /// the brand accent to the accent manager of the control library. Returns the accent.
    /// </summary>
    private static Color ApplyPalette(ApplicationTheme theme)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        var palette = merged.FirstOrDefault(d => d.Source?.OriginalString.Contains("/Palette.", StringComparison.OrdinalIgnoreCase) == true);
        if (palette is null)
        {
            palette = new ResourceDictionary();
            merged.Add(palette);
        }
        palette.Source = new Uri(PalettePath(theme), UriKind.Relative);
        return (Color)palette["BrandAccentColor"];
    }

    /// <summary>
    /// In a Windows contrast theme the selection takes the highlight pair of the system (fill and text); without one the
    /// keys of the palette apply. The other colors of the app come from its own palette in every case.
    /// </summary>
    public static void ApplyContrastSelection(bool highContrast)
    {
        if (Application.Current is not { } application) return;
        (string Key, SolidColorBrush Brush)[] pairs =
        [
            ("SelectionFillBrush", new SolidColorBrush(SystemColors.HighlightColor)),
            ("SelectionIndicatorBrush", new SolidColorBrush(SystemColors.HighlightTextColor)),
            ("SelectionTextBrush", new SolidColorBrush(SystemColors.HighlightTextColor))
        ];
        foreach (var (key, brush) in pairs)
        {
            if (highContrast) application.Resources[key] = brush;
            else application.Resources.Remove(key);
        }
    }

    /// <summary>
    /// Swaps the theme dictionary and repaints every open window. The library repaints the
    /// main window and the windows it owns only; a window opened on its own, such as the
    /// Workbench, keeps the old backdrop without the loop below. DWM keeps the old frame and
    /// backdrop color after a dark-mode change until the frame is recalculated.
    /// </summary>
    public static void Apply(ApplicationTheme theme)
    {
        if (Application.Current is null) return;
        // The Windows accent is not used: the brand palette of the theme sets the accent and the status colors.
        var accent = ApplyPalette(theme);
        ApplicationThemeManager.Apply(theme, Backdrop, updateAccent: false);
        ApplicationAccentColorManager.Apply(accent, theme);
        ApplyContrastSelection(SystemParameters.HighContrast);
        foreach (var window in Application.Current.Windows.OfType<FluentWindow>())
        {
            window.WindowBackdropType = Backdrop;
            WindowBackgroundManager.UpdateBackground(window, theme, window.WindowBackdropType);
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
                SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
    }
}
