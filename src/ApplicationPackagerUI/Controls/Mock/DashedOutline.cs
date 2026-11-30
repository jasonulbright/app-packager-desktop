using System.Windows;
using System.Windows.Media;

namespace ApplicationPackagerUI.Controls.Mock;

/// <summary>
/// A dashed border of 1 px with round corners, as the browser of the mock draws it: one path runs around the whole outline, from the end of the
/// upper left corner clockwise. Its dashes are 3 px. The number of dashes is the length of the path plus 2 px, divided by 5 px and rounded, and
/// the gaps are equal, so the pattern closes without a joint. The first dash starts at the start of the path. The values are measured on the
/// mock images. The mock fills the face of a dashed box to its outer edge, so the template gives such a face no border.
/// </summary>
public sealed class DashedOutline : FrameworkElement
{
    private const double Dash = 3, Gap = 2;

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(DashedOutline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(DashedOutline),
        new FrameworkPropertyMetadata(5d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double w = ActualWidth, h = ActualHeight;
        if (Stroke is not { } brush || w < 2 || h < 2) return;
        var radius = Math.Max(0, Math.Min(Radius, Math.Min(w, h) / 2));
        // The path runs along the middle of the 1 px line.
        var corner = Math.Max(0, radius - 0.5);
        double left = 0.5, top = 0.5, right = w - 0.5, bottom = h - 0.5;
        var length = 2 * (right - left - 2 * corner) + 2 * (bottom - top - 2 * corner) + 2 * Math.PI * corner;
        var count = Math.Max(1, Math.Round((length + Gap) / (Dash + Gap)));
        var period = length / count;
        // The dash array and its offset count in units of the pen width, which is 1 px.
        var pen = new Pen(brush, 1) { DashStyle = new DashStyle([Dash, period - Dash], 0), DashCap = PenLineCap.Flat };

        var outline = new StreamGeometry();
        using (var context = outline.Open())
        {
            var size = new Size(corner, corner);
            void Corner(Point to) => context.ArcTo(to, size, 0, false, SweepDirection.Clockwise, true, true);
            context.BeginFigure(new Point(left + corner, top), false, true);
            context.LineTo(new Point(right - corner, top), true, true);
            Corner(new Point(right, top + corner));
            context.LineTo(new Point(right, bottom - corner), true, true);
            Corner(new Point(right - corner, bottom));
            context.LineTo(new Point(left + corner, bottom), true, true);
            Corner(new Point(left, bottom - corner));
            context.LineTo(new Point(left, top + corner), true, true);
            Corner(new Point(left + corner, top));
        }
        drawingContext.DrawGeometry(null, pen, outline);
    }
}
