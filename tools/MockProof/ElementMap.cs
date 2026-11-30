using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ApplicationPackagerUI.Controls.Mock;

namespace MockProof;

/// <summary>
/// For each capture of a window, the boxes of what stands in it: text, glyphs of the icon font, titles, the corners of round shapes and drawn
/// shapes. The review of the differing regions reads them to name what a region stands on.
/// </summary>
internal static class ElementMap
{
    private static readonly Dictionary<Window, List<string>> Boxes = new();

    public static void Read(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var lines = new List<string>();
        void Add(string kind, Rect box, string text) =>
            lines.Add($"{kind}\t{(int)Math.Floor(box.X)}\t{(int)Math.Floor(box.Y)}\t{(int)Math.Ceiling(box.Width)}\t{(int)Math.Ceiling(box.Height)}\t{text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')}");
        void Walk(DependencyObject at)
        {
            if (at is UIElement { IsVisible: false }) return;
            if (at is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0, Opacity: > 0 } element && element.IsDescendantOf(root))
            {
                var box = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                box.Offset(VisualTreeHelper.GetOffset(root).X, VisualTreeHelper.GetOffset(root).Y);
                switch (element)
                {
                    case Ico icon: Add("icon", box, icon.Glyph ?? ""); break;
                    case TextBlock text when !string.IsNullOrEmpty(text.Text) || text.Inlines.Count > 0: Add("text", box, text.Text); break;
                    case System.Windows.Controls.TextBox field when field.Text.Length > 0: Add("textbox", box, field.Text); break;
                    case TrackedText title: Add("title", box, title.Text); break;
                    case System.Windows.Shapes.Rectangle { RadiusX: > 0 } rectangle: Corners(box, rectangle.RadiusX); break;
                    case System.Windows.Shapes.Rectangle: break;
                    case System.Windows.Shapes.Shape: Add("shape", box, element.GetType().Name); break;
                    case ChevronMark: Add("shape", box, nameof(ChevronMark)); break;
                    case DashedOutline dashed: Add("dashed", box, ""); Corners(box, dashed.Radius); break;
                    case System.Windows.Controls.Image: Add("image", box, ""); break;
                    case Border border when border.CornerRadius != default(CornerRadius):
                        var radius = Math.Max(Math.Max(border.CornerRadius.TopLeft, border.CornerRadius.TopRight), Math.Max(border.CornerRadius.BottomLeft, border.CornerRadius.BottomRight));
                        Corners(box, radius);
                        break;
                }
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i));
        }
        void Corners(Rect box, double radius)
        {
            var side = Math.Ceiling(radius) + 2;
            foreach (var x in new[] { box.Left - 1, box.Right - side + 1 })
                foreach (var y in new[] { box.Top - 1, box.Bottom - side + 1 }) Add("corner", new Rect(x, y, side, side), "");
        }
        Walk(window);
        Boxes[window] = lines;
    }

    /// <summary>Writes the boxes of the captured window, moved to where the window stands in the saved image.</summary>
    public static void Save(Window window, int left, int top, List<string> to)
    {
        if (!Boxes.TryGetValue(window, out var lines)) return;
        foreach (var line in lines)
        {
            var parts = line.Split('\t');
            parts[1] = (int.Parse(parts[1]) + left).ToString();
            parts[2] = (int.Parse(parts[2]) + top).ToString();
            to.Add(string.Join('\t', parts));
        }
    }

    /// <summary>The boxes of the image that is saved next.</summary>
    public static List<string> Current { get; } = new();
}
