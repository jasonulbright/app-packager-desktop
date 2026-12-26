using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Size = System.Windows.Size;
using Brushes = System.Windows.Media.Brushes;
using TextBlock = System.Windows.Controls.TextBlock;
using FlowDirection = System.Windows.FlowDirection;

namespace ApplicationPackagerUI.Controls;

/// <summary>
/// Keeps the width of a label that is set in a heavier weight when it is selected (Q-298): it asks for the width of the text in
/// <see cref="FontWeights.SemiBold"/> in both states, so the selection never clips the label and never moves what stands beside it.
/// </summary>
public sealed class BoldReserve : Decorator
{
    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(constraint);
        var extra = 0.0;
        foreach (var block in Blocks(this))
        {
            var more = WidthAt(block, FontWeights.SemiBold) - WidthAt(block, block.FontWeight);
            extra = Math.Max(extra, more);
        }
        return new Size(size.Width + Math.Ceiling(extra), size.Height);
    }

    private double WidthAt(TextBlock block, FontWeight weight) =>
        new FormattedText(block.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(block.FontFamily, block.FontStyle, weight, block.FontStretch), block.FontSize, Brushes.Black,
            null, TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;

    private static IEnumerable<TextBlock> Blocks(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock block) yield return block;
            foreach (var below in Blocks(child)) yield return below;
        }
    }
}
