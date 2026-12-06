using System.Globalization;
using System.Windows.Data;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The text of a tip that comes from a view-model property or a field label. WPF shows no tip for a null value, and the tip style hides a tip
/// without text, so a bound tip that is empty at run time shows nothing. This converter closes that case. Two forms of the parameter:
/// <list type="bullet">
/// <item>A text without a placeholder is the default. The tip is the bound text, or the default when the bound text is null or white space.</item>
/// <item>A text with {0} is a format. The tip is the format with the bound text in place of {0}, and "this value" when the bound text is empty.
/// A format can carry a second part after a bar, "format|text": that text is the tip when the bound text is empty.
/// Binding.StringFormat does not apply to the object-typed ToolTip property, so the format goes through this converter and the tip is a string.</item>
/// </list>
/// </summary>
public sealed class TipTextConverter : IValueConverter
{
    public static TipTextConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        var fallback = parameter as string ?? "";
        if (fallback.Contains("{0}", StringComparison.Ordinal))
        {
            // "format|text when empty": the second part is the tip when the bound text is empty.
            var parts = fallback.Split('|', 2);
            if (string.IsNullOrWhiteSpace(text) && parts.Length > 1) return parts[1];
            return string.Format(culture, parts[0], string.IsNullOrWhiteSpace(text) ? "this value" : text);
        }
        if (!string.IsNullOrWhiteSpace(text)) return text;
        // A tip that is not a text (an element) keeps its value; only an empty text takes the default.
        return value is null or string ? fallback : value;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// True when the content of a tip shows nothing: an empty or white-space text, an empty text block, or an empty content control. The tip style
/// hides such a tip, so it never opens as an empty box.
/// </summary>
public sealed class TipIsEmptyConverter : IValueConverter
{
    public static TipIsEmptyConverter Instance { get; } = new();

    public static bool IsEmpty(object? content) => content switch
    {
        null => false,
        string text => string.IsNullOrWhiteSpace(text),
        System.Windows.Controls.TextBlock block => block.Inlines.All(i => i is System.Windows.Documents.Run run && string.IsNullOrWhiteSpace(run.Text)),
        System.Windows.Controls.ContentControl control => control.Content is null || IsEmpty(control.Content),
        _ => false
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => IsEmpty(value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
