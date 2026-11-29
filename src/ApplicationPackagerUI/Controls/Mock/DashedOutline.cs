using System.Windows;
using System.Windows.Media;

namespace ApplicationPackagerUI.Controls.Mock;

/// <summary>
/// A dashed border of 1 px with round corners, as the browser of the mock draws it: each side starts with a dash at the end of its corner,
/// the dashes are 3 px with 2 px between them, and each corner holds one dash at its middle. A dash array on a Rectangle runs on around the
/// whole outline, so its dashes fall between pixels and show half lit ends.
/// </summary>
public sealed class DashedOutline : FrameworkElement
{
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
        // The dash array counts in units of the pen width, which is 1 px.
        var sides = new Pen(brush, 1) { DashStyle = new DashStyle([3d, 2d], 0), DashCap = PenLineCap.Flat };
        void Side(Point from, Point to) => drawingContext.DrawLine(sides, from, to);
        if (w > 2 * radius)
        {
            Side(new Point(radius, 0.5), new Point(w - radius, 0.5));
            Side(new Point(radius, h - 0.5), new Point(w - radius, h - 0.5));
        }
        if (h > 2 * radius)
        {
            Side(new Point(0.5, radius), new Point(0.5, h - radius));
            Side(new Point(w - 0.5, radius), new Point(w - 0.5, h - radius));
        }
        if (radius < 1) return;
        var pen = new Pen(brush, 1);
        var middle = radius - 0.5;
        foreach (var (cx, cy, start) in new[] { (radius, radius, 180d), (w - radius, radius, 270d), (w - radius, h - radius, 0d), (radius, h - radius, 90d) })
        {
            Point On(double degrees) => new(cx + middle * Math.Cos(degrees * Math.PI / 180), cy + middle * Math.Sin(degrees * Math.PI / 180));
            var dash = new StreamGeometry();
            using (var context = dash.Open())
            {
                context.BeginFigure(On(start + 27), false, false);
                context.ArcTo(On(start + 63), new Size(middle, middle), 0, false, SweepDirection.Clockwise, true, false);
            }
            drawingContext.DrawGeometry(null, pen, dash);
        }
    }
}
