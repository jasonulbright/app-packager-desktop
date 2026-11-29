using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// Keeps the surface of every window with the app's own frame opaque, so WPF draws its text with the subpixel (ClearType) smoothing of
/// Windows. A WindowChrome with a glass frame makes the surface transparent, and WPF then draws gray text. That stays so for the life of the
/// window, also after the glass is removed, so the glass frame is taken out of each WindowChrome before the window uses it. Without a glass
/// frame, WindowChrome cuts the window to a region, which takes away the shadow, the border and the rounded corners that Windows draws. This
/// class removes the region again and asks Windows for a one pixel frame at the bottom, under the opaque content.
/// </summary>
public static class OpaqueWindowSurface
{
    private const int WmWindowPosChanged = 0x0047, WmDpiChanged = 0x02E0, WmThemeChanged = 0x031A, WmDwmCompositionChanged = 0x031E;

    private static bool _registered;

    private static readonly DependencyProperty HookedProperty =
        DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(OpaqueWindowSurface), new PropertyMetadata(false));

    /// <summary>Registers the rule once, before the first window; every window that gets a WindowChrome after this call follows it.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        WindowChrome.WindowChromeProperty.OverrideMetadata(typeof(Window), new FrameworkPropertyMetadata(null, null, WithoutGlass));
    }

    private static object? WithoutGlass(DependencyObject element, object? value)
    {
        if (element is not Window window || value is not WindowChrome chrome) return value;
        Follow(window);
        if (chrome.GlassFrameThickness == default) return chrome;
        var opaque = (WindowChrome)chrome.Clone();
        opaque.GlassFrameThickness = new Thickness(0);
        return opaque;
    }

    private static void Follow(Window window)
    {
        if ((bool)window.GetValue(HookedProperty)) return;
        window.SetValue(HookedProperty, true);
        if (PresentationSource.FromVisual(window) is HwndSource source) Hook(window, source);
        else window.SourceInitialized += (_, _) => { if (PresentationSource.FromVisual(window) is HwndSource created) Hook(window, created); };
    }

    private static void Hook(Window window, HwndSource source)
    {
        var pending = false;
        void Later()
        {
            if (pending) return;
            pending = true;
            // After the message: WindowChrome sets its region while it handles the same message.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                pending = false;
                Restore(source.Handle);
            });
        }
        source.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
        {
            if (message is WmWindowPosChanged or WmDpiChanged or WmThemeChanged or WmDwmCompositionChanged) Later();
            return IntPtr.Zero;
        });
        window.Activated += (_, _) => Later();
        window.StateChanged += (_, _) => Later();
        Later();
    }

    private static void Restore(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        // GetWindowRgnBox answers 0 for a window without a region. The check also ends the round of messages that a removal starts.
        if (GetWindowRgnBox(handle, out _) != 0) _ = SetWindowRgn(handle, IntPtr.Zero, true);
        var margins = new Margins { Bottom = 1 };
        _ = DwmExtendFrameIntoClientArea(handle, ref margins);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(IntPtr window, out Box box);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
}
