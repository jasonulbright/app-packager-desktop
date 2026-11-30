using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bitmap = System.Drawing.Bitmap;
using Graphics = System.Drawing.Graphics;

namespace MockProof;

/// <summary>
/// The pixels that the running window puts on the desktop. The tool runs in the signed-in session of a lab user and takes each window from
/// the desktop compositor (PrintWindow with the full content flag), also the part of it that is past the edge of the screen. So the image
/// carries the text smoothing that the screen shows: the tool sets no smoothing of its own and draws no window into a bitmap itself.
/// <see cref="Screen"/> copies the screen (CopyFromScreen), which the real-* scenes save to show that the two agree.
/// </summary>
internal static class RealScreen
{
    private const uint RenderFullContent = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr window, IntPtr context, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rectangle rectangle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    /// <summary>Puts the pointer on the task bar, so that no control of a window draws as one under the pointer.</summary>
    public static void ParkPointer() => SetCursorPos(2, (int)SystemParameters.PrimaryScreenHeight - 2);

    /// <summary>The content of the window, cut out of the picture that the compositor holds for it.</summary>
    public static BitmapSource Window(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        GetWindowRect(handle, out var bounds);
        using var bitmap = new Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var context = graphics.GetHdc();
            try
            {
                if (!PrintWindow(handle, context, RenderFullContent)) throw new InvalidOperationException("PrintWindow failed");
            }
            finally { graphics.ReleaseHdc(context); }
        }
        var root = (FrameworkElement)window.Content;
        var origin = root.PointToScreen(new System.Windows.Point(0, 0));
        return new CroppedBitmap(Read(bitmap), new Int32Rect((int)Math.Round(origin.X) - bounds.Left, (int)Math.Round(origin.Y) - bounds.Top,
            (int)Math.Round(root.ActualWidth), (int)Math.Round(root.ActualHeight)));
    }

    /// <summary>The primary screen as it is.</summary>
    public static BitmapSource Screen()
    {
        using var bitmap = new Bitmap((int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
        return Read(bitmap);
    }

    private static BitmapSource Read(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * bitmap.Height, data.Stride);
            source.Freeze();
            return source;
        }
        finally { bitmap.UnlockBits(data); }
    }

    public static void Describe(Window window)
    {
        var source = (HwndSource)PresentationSource.FromVisual(window)!;
        Console.WriteLine($"{window.GetType().Name}: surface {source.CompositionTarget!.BackgroundColor}, layered {source.UsesPerPixelOpacity}, " +
            $"smoothing of the session {NativeText.Describe()}");
    }
}
