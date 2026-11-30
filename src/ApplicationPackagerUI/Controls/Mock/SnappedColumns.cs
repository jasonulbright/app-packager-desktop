using System.Windows;
using System.Windows.Controls;

namespace ApplicationPackagerUI.Controls.Mock;

/// <summary>
/// Columns of one width with a gap between them, with each edge on the whole pixel that is nearest to its exact place, as the browser of the
/// mock draws a grid of equal columns. A UniformGrid with layout rounding gives every column the same rounded width, so an edge can stand a
/// pixel away.
/// </summary>
public sealed class SnappedColumns : Panel
{
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(SnappedColumns),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private List<UIElement> Shown => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    private (double Left, double Right) Edges(int column, int count, double width)
    {
        var step = (width + Gap) / count;
        return (Math.Round(column * step, MidpointRounding.AwayFromZero), Math.Round((column + 1) * step - Gap, MidpointRounding.AwayFromZero));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        if (shown.Count == 0) return new Size();
        var bounded = !double.IsInfinity(availableSize.Width);
        double widest = 0, height = 0;
        for (var i = 0; i < shown.Count; i++)
        {
            var width = double.PositiveInfinity;
            if (bounded) { var (left, right) = Edges(i, shown.Count, availableSize.Width); width = Math.Max(0, right - left); }
            shown[i].Measure(new Size(width, availableSize.Height));
            widest = Math.Max(widest, shown[i].DesiredSize.Width);
            height = Math.Max(height, shown[i].DesiredSize.Height);
        }
        return new Size(bounded ? availableSize.Width : widest * shown.Count + Gap * (shown.Count - 1), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        for (var i = 0; i < shown.Count; i++)
        {
            var (left, right) = Edges(i, shown.Count, finalSize.Width);
            shown[i].Arrange(new Rect(left, 0, Math.Max(0, right - left), finalSize.Height));
        }
        return finalSize;
    }
}
