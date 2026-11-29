using System.Windows;
using System.Windows.Media;

namespace ApplicationPackagerUI.Controls.Mock;

/// <summary>
/// The arrow of a drop-down box: two lines of 1.8 px that meet 4 px below their ends, 8 px apart. Only its origin goes to a whole pixel. A path
/// in a box that snaps to pixels also moves its other edges to whole pixels, so the arrow gets another height or width.
/// </summary>
public sealed class ChevronMark : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(ChevronMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Geometry Lines = Geometry.Parse("M 0,0 L 4,4 L 8,0");

    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    // The box of the two lines with their width, so the arrow takes the place that a path with these lines takes.
    protected override Size MeasureOverride(Size availableSize) => new(8.64, 5.27);

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Stroke is not { } brush) return;
        drawingContext.PushGuidelineSet(new GuidelineSet([0], [0]));
        drawingContext.DrawGeometry(null, new Pen(brush, 1.8), Lines);
        drawingContext.Pop();
    }
}
