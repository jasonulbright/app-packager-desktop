using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace MockProof;

/// <summary>
/// A test of one cause of difference, not a part of the application. With MOCKPROOF_QUARTER=1 each plain TextBlock of a window is hidden and
/// its text is drawn over it as glyph runs with each glyph on a quarter of a pixel, as the browser of the mock places glyphs, with the same
/// font, brush, shaping and line breaks. A differing region that the drawing removes comes from the positions of the glyphs: the pixels of the
/// glyphs themselves are then the pixels of the mock. The images of such a run are no proof of the application.
/// </summary>
internal static class QuarterGlyphs
{
    public static bool On { get; } = Environment.GetEnvironmentVariable("MOCKPROOF_QUARTER") is { Length: > 0 } value && value != "off";

    // The start of each line moves by this many pixels: the browser of the mock starts a line between two pixels where its layout does, and
    // WPF with layout rounding starts it on a whole pixel.
    private static readonly double Shift =
        double.TryParse(Environment.GetEnvironmentVariable("MOCKPROOF_QUARTER"), NumberStyles.Float, CultureInfo.InvariantCulture, out var shift) ? shift : 0;

    /// <summary>Draws the text of the window on quarter pixels until the returned object is disposed.</summary>
    public static IDisposable Apply(Window window)
    {
        var added = new List<(TextBlock Block, AdornerLayer Layer, Adorner Drawing, object Opacity)>();
        int skipped = 0;
        foreach (var block in Tree(window).OfType<TextBlock>().ToList())
        {
            if (!block.IsVisible || block.ActualWidth < 1 || block.Opacity < 1) continue;
            var inlines = block.Inlines.ToList();
            var text = inlines.Count <= 1 ? block.Text : null;
            if (string.IsNullOrEmpty(text) || AdornerLayer.GetAdornerLayer(block) is not { } layer)
            {
                if (!string.IsNullOrEmpty(block.Text) || inlines.Count > 1) skipped++;
                continue;
            }
            var drawing = new Drawing(block, text);
            added.Add((block, layer, drawing, block.ReadLocalValue(UIElement.OpacityProperty)));
            layer.Add(drawing);
            block.Opacity = 0;
        }
        Console.WriteLine($"quarter glyphs: {added.Count} texts drawn, {skipped} left as they are");
        window.UpdateLayout();
        return new Undo(added);
    }

    private sealed class Undo(List<(TextBlock Block, AdornerLayer Layer, Adorner Drawing, object Opacity)> added) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (block, layer, drawing, opacity) in added)
            {
                layer.Remove(drawing);
                if (opacity == DependencyProperty.UnsetValue) block.ClearValue(UIElement.OpacityProperty);
                else block.SetValue(UIElement.OpacityProperty, opacity);
            }
        }
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static double Quarter(double value) => Math.Floor(value * 4 + 0.5) / 4;

    private sealed class Drawing : Adorner
    {
        private readonly TextBlock _block;
        private readonly string _text;

        public Drawing(TextBlock block, string text) : base(block)
        {
            (_block, _text) = (block, text);
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext context)
        {
            var padding = _block.Padding;
            var width = Math.Max(0, _block.ActualWidth - padding.Left - padding.Right);
            var typeface = new Typeface(_block.FontFamily, _block.FontStyle, _block.FontWeight, _block.FontStretch);
            var run = new Run(typeface, _block.FontSize, _block.Foreground);
            var wraps = _block.TextWrapping != TextWrapping.NoWrap;
            var paragraph = new Paragraph(run, _block.TextWrapping, _block.LineHeight);
            using var formatter = TextFormatter.Create(TextOptions.GetTextFormattingMode(_block));
            var source = new Source(_text, run);
            var top = padding.Top;
            TextLineBreak? broken = null;
            for (var at = 0; at < _text.Length;)
            {
                // A line that does not wrap is formatted without a limit and placed by the alignment of the block.
                using var line = formatter.FormatLine(source, at, wraps ? width + 0.01 : 0, paragraph, broken);
                var free = width - line.WidthIncludingTrailingWhitespace;
                var left = padding.Left + Shift + _block.TextAlignment switch { TextAlignment.Center => free / 2, TextAlignment.Right => free, _ => 0 };
                // The first baseline is the one of the block itself, so that a line height of the block moves the drawing as it moves the block.
                var baseline = Math.Round(_block.BaselineOffset + top - padding.Top);
                var x = left;
                foreach (var indexed in line.GetIndexedGlyphRuns())
                {
                    var glyphs = indexed.GlyphRun;
                    var count = glyphs.GlyphIndices.Count;
                    var steps = new double[count];
                    var start = Quarter(x);
                    double exact = x, placed = start;
                    for (var i = 0; i < count; i++)
                    {
                        exact += glyphs.AdvanceWidths[i];
                        var next = Quarter(exact);
                        steps[i] = next - placed;
                        placed = next;
                    }
                    x = exact;
                    context.DrawGlyphRun(_block.Foreground, new GlyphRun(glyphs.GlyphTypeface, glyphs.BidiLevel, false, glyphs.FontRenderingEmSize,
                        (float)VisualTreeHelper.GetDpi(_block).PixelsPerDip, glyphs.GlyphIndices, new System.Windows.Point(start, baseline), steps,
                        glyphs.GlyphOffsets, null, null, null, null, null));
                }
                top += line.Height;
                at += line.Length;
                broken = line.GetTextLineBreak();
                if (!wraps) break;
            }
        }
    }

    private sealed class Source(string text, TextRunProperties properties) : TextSource
    {
        public override TextRun GetTextRun(int textSourceCharacterIndex) => textSourceCharacterIndex < text.Length
            ? new TextCharacters(text, textSourceCharacterIndex, text.Length - textSourceCharacterIndex, properties)
            : new TextEndOfParagraph(1);

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.CurrentUICulture, new CharacterBufferRange("", 0, 0)));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
    }

    private sealed class Run(Typeface typeface, double size, System.Windows.Media.Brush brush) : TextRunProperties
    {
        public override Typeface Typeface => typeface;
        public override double FontRenderingEmSize => size;
        public override double FontHintingEmSize => size;
        public override TextDecorationCollection? TextDecorations => null;
        public override System.Windows.Media.Brush ForegroundBrush => brush;
        public override System.Windows.Media.Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => CultureInfo.GetCultureInfo("en-US");
        public override TextEffectCollection? TextEffects => null;
    }

    private sealed class Paragraph(TextRunProperties run, TextWrapping wrapping, double lineHeight) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => double.IsNaN(lineHeight) ? 0 : lineHeight;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => run;
        public override TextWrapping TextWrapping => wrapping;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }
}
