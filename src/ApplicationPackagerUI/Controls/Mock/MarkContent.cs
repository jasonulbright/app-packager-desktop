using System.Windows;
using System.Windows.Media;
using ApplicationPackagerUI.Helpers;

namespace ApplicationPackagerUI.Controls.Mock;

/// <summary>
/// The inside of an application mark: the icon, or the two letters while there is none. The square around it belongs to the place that draws
/// the mark.
/// </summary>
public sealed class MarkContent : System.Windows.Controls.Grid
{
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(nameof(Mark), typeof(ApplicationMark), typeof(MarkContent),
        new PropertyMetadata(null, (d, _) => ((MarkContent)d).Draw()));

    public static readonly DependencyProperty TextStyleProperty = DependencyProperty.Register(nameof(TextStyle), typeof(Style), typeof(MarkContent),
        new PropertyMetadata(null, (d, e) => ((MarkContent)d).Letters.Style = (Style?)e.NewValue));

    public MarkContent()
    {
        RenderOptions.SetBitmapScalingMode(Icon, BitmapScalingMode.HighQuality);
        Children.Add(Letters);
        Children.Add(Icon);
        Draw();
    }

    public ApplicationMark? Mark { get => (ApplicationMark?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    /// <summary>The style of the letters.</summary>
    public Style? TextStyle { get => (Style?)GetValue(TextStyleProperty); set => SetValue(TextStyleProperty, value); }

    public System.Windows.Controls.TextBlock Letters { get; } = new();

    public System.Windows.Controls.Image Icon { get; } = new() { Width = 18, Height = 18, Stretch = Stretch.Uniform };

    private void Draw()
    {
        var image = Mark?.Image;
        Icon.Source = image;
        Icon.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        Letters.Text = Mark?.Letters ?? "";
        // A file that cannot be read leaves the letters.
        Letters.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
