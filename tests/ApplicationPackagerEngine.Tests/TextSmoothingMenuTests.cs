using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.Services;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The text smoothing of the pop-ups leaves the highlight of a menu alone. The root of the item template is the layer that the template
/// paints for the highlighted item, so it holds no local Background, also in a menu that opens again after a change of the theme. The opaque
/// layer that the text needs lies behind that root and has the color of the surface of the menu of the shown theme.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TextSmoothingMenuTests
{
    private static MenuItem Item(string header) => new() { Header = header };

    private static Border Root(MenuItem item)
    {
        Assert.True(VisualTreeHelper.GetChildrenCount(item) > 0, $"{item.Header} has no template.");
        return Assert.IsType<Border>(VisualTreeHelper.GetChild(item, 0), exactMatch: false);
    }

    private static Color Fill(Border root) => root.Background is SolidColorBrush brush ? brush.Color : Colors.Transparent;

    private static Color SurfaceBehind(DependencyObject element)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is Border { Background: SolidColorBrush { Color.A: 255 } surface }) return surface.Color;
        throw new InvalidOperationException("The menu has no opaque surface.");
    }

    // The input manager of an off-screen window gives no keyboard focus to rely on, so the test sets the state that the arrow keys set.
    private static void Highlight(MenuItem item, bool value) =>
        typeof(MenuItem).GetProperty(nameof(MenuItem.IsHighlighted))!
            .SetValue(item, value);

    private static void AssertHighlightShows(Window window, MenuItem marked, MenuItem plain, string where)
    {
        foreach (var item in new[] { marked, plain })
        {
            Assert.Equal(ClearTypeHint.Enabled, RenderOptions.GetClearTypeHint(item));
            Assert.NotEqual(BaseValueSource.Local, DependencyPropertyHelper.GetValueSource(Root(item), Border.BackgroundProperty).BaseValueSource);
        }
        var panel = Assert.IsType<System.Windows.Controls.Panel>(VisualTreeHelper.GetParent(plain), exactMatch: false);
        var layer = Assert.IsType<SolidColorBrush>(panel.Background, exactMatch: false).Color;
        Assert.Equal(255, layer.A);
        Assert.Equal(SurfaceBehind(panel), layer);
        Highlight(marked, true);
        Settle(window);
        Assert.True(marked.IsHighlighted && !plain.IsHighlighted, $"{where}: the item did not take the highlight.");
        var (on, off) = (Fill(Root(marked)), Fill(Root(plain)));
        Assert.True(on != off, $"{where}: the highlighted item has the background of a plain item ({on}).");
        Highlight(marked, false);
        Settle(window);
        Assert.Equal(off, Fill(Root(marked)));
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void AHighlightedMenuItemShowsAlsoAfterAChangeOfTheTheme(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            Application.Current.Resources.MergedDictionaries.Add(Palette(theme));
            TextSmoothing.Register();
            var (first, second, parent, childOne, childTwo) = (Item("First"), Item("Second"), Item("More"), Item("Child one"), Item("Child two"));
            parent.Items.Add(childOne);
            parent.Items.Add(childTwo);
            var menu = new ContextMenu { Items = { first, second, new Separator(), parent } };
            var target = new Button { Content = "Menu", ContextMenu = menu };
            var window = new Window { Width = 400, Height = 300, Content = target };
            Show(window);
            try
            {
                var surfaces = new List<Color>();
                var other = theme == ApplicationTheme.Light ? ApplicationTheme.Dark : ApplicationTheme.Light;
                foreach (var shown in new[] { theme, other })
                {
                    if (shown != theme)
                    {
                        ForgetThemeHandlers();
                        ThemeApplier.Apply(shown);
                    }
                    menu.PlacementTarget = target;
                    menu.IsOpen = true;
                    StaTestHelper.PumpUntil(() => first.IsLoaded);
                    Settle(window);
                    AssertHighlightShows(window, first, second, $"{shown}, context menu");
                    surfaces.Add(SurfaceBehind(VisualTreeHelper.GetParent(first)));
                    parent.IsSubmenuOpen = true;
                    StaTestHelper.PumpUntil(() => childOne.IsLoaded);
                    Settle(window);
                    AssertHighlightShows(window, childOne, childTwo, $"{shown}, submenu");
                    parent.IsSubmenuOpen = false;
                    menu.IsOpen = false;
                    Settle(window);
                }
                Assert.NotEqual(surfaces[0], surfaces[1]);
            }
            finally
            {
                menu.IsOpen = false;
                window.Close();
            }
        });
    }

    // Each FluentWindow adds a handler to a static event of the control library and never removes it. The handler of a window of an earlier test
    // runs on a thread that has ended, and a change of the theme then fails with a thread access error.
    private static void ForgetThemeHandlers() =>
        typeof(ApplicationThemeManager).GetField(nameof(ApplicationThemeManager.Changed), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .SetValue(null, null);
}
