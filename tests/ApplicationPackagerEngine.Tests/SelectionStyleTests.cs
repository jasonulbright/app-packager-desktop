using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Pages;
using ApplicationPackagerUI.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Appearance;
using Xunit.Abstractions;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using DataGrid = System.Windows.Controls.DataGrid;
using DataGridRow = System.Windows.Controls.DataGridRow;
using ListBox = System.Windows.Controls.ListBox;
using NavigationViewItem = Wpf.Ui.Controls.NavigationViewItem;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBlock = System.Windows.Controls.TextBlock;
using TreeView = System.Windows.Controls.TreeView;
using Point = System.Windows.Point;
using SystemColors = System.Windows.SystemColors;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-298: one selection in the whole app, for the sidebar, lists, trees, grids and drop-down lists. One fill (SelectionFillBrush), one shape (a 4 px backplate with a
/// 3 x 16 pill), the whole width of the column, and no label that touches or passes its edge in the heavier text of a selected entry.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SelectionStyleTests : IDisposable
{
    private static readonly XNamespace P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The room between the end of a label and the edge of its selection.</summary>
    private const double LabelPadding = 8;

    private readonly ITestOutputHelper _output;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-selection-" + Guid.NewGuid().ToString("N"));
    private readonly string? _savedRoot = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public SelectionStyleTests(ITestOutputHelper output)
    {
        _output = output;
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _savedRoot);
        TestCleanup.DeleteDirectory(_root);
    }

    private static IEnumerable<(string File, XDocument Document)> Views()
    {
        var root = Path.Combine(CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");
        return Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(f => (Path.GetRelativePath(root, f), XDocument.Load(f)));
    }

    private static string Owner(XElement element) =>
        element.AncestorsAndSelf().Select(a => (string?)a.Attribute(X + "Key")).FirstOrDefault(k => k is not null) ?? "(no key)";

    /// <summary>
    /// Every template of a selectable item, in every view, takes the shared face and pill. The exceptions are not rows: the group caption of the Settings tree (never
    /// selected) and the two tab rows, which mark the chosen tab with a line under it (their fill is checked below).
    /// </summary>
    [Fact]
    public void NoViewDrawsASelectionOfItsOwn()
    {
        string[] containers = ["ListBoxItem", "ListViewItem", "DataGridRow", "TreeViewItem", "ComboBoxItem", "ui:NavigationViewItem"];
        var offenders = new List<string>();
        foreach (var (file, document) in Views())
            foreach (var template in document.Descendants(P + "ControlTemplate").Where(t => containers.Contains((string?)t.Attribute("TargetType"))))
            {
                if (Owner(template) is "Mk.Settings.TreeGroup" or "WD.ObjectTab") continue;
                var styles = template.Descendants().Select(e => (string?)e.Attribute("Style")).ToList();
                if (!styles.Contains("{StaticResource SelectionFace}") || !styles.Contains("{StaticResource SelectionPill}")) offenders.Add($"{file}: {Owner(template)}");
            }

        Assert.True(offenders.Count == 0, "These item templates draw their own selection: " + string.Join(", ", offenders));
    }

    [Fact]
    public void EveryFillOfASelectedEntryIsTheOneSelectionBrush()
    {
        var offenders = new List<string>();
        foreach (var (file, document) in Views())
        {
            var triggers = document.Descendants().Where(e =>
                (e.Name == P + "Trigger" && (string?)e.Attribute("Property") is "IsSelected" or "IsActive" or "mk:Mk.IsCurrent")
                || (e.Name == P + "DataTrigger" && SelectionBinding((string?)e.Attribute("Binding"))));
            offenders.AddRange(triggers.Elements(P + "Setter")
                // The line under a chosen tab is its mark, not its fill.
                .Where(s => (string?)s.Attribute("TargetName") != "TabHeaderUnderline")
                .Where(s => (string?)s.Attribute("Property") is "Background" or "Panel.Background" && (string?)s.Attribute("Value") != "{DynamicResource SelectionFillBrush}")
                .Select(s => $"{file}: {Owner(s)} fills with {(string?)s.Attribute("Value")}"));
        }

        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    private static bool SelectionBinding(string? binding) =>
        binding is not null && new[] { "IsSelected", "IsCurrent", "IsActive", "IsChosen" }.Any(name => binding.Contains(name, StringComparison.Ordinal));

    /// <summary>A data template that fills the chosen entry (a step list, for one) takes the shared face and pill too.</summary>
    [Fact]
    public void ADataTemplateThatFillsTheChosenEntryTakesTheSharedShapes()
    {
        var checkedTemplates = 0;
        var offenders = new List<string>();
        foreach (var (file, document) in Views())
            foreach (var template in document.Descendants(P + "DataTemplate"))
            {
                var fills = template.Descendants(P + "DataTrigger").Where(t => SelectionBinding((string?)t.Attribute("Binding")))
                    .Elements(P + "Setter").Any(s => (string?)s.Attribute("Property") is "Background" or "Panel.Background");
                if (!fills) continue;
                checkedTemplates++;
                var styles = template.Descendants().Select(e => (string?)e.Attribute("Style")).ToList();
                if (!styles.Contains("{StaticResource SelectionFace}") || !styles.Contains("{StaticResource SelectionPill}")) offenders.Add($"{file}: {Owner(template)}");
            }

        Assert.True(checkedTemplates >= 1, "No data template with a selection fill: the step list is gone or the scan is wrong.");
        Assert.True(offenders.Count == 0, "These data templates draw their own selection: " + string.Join(", ", offenders));
    }

    /// <summary>One tab in the whole app: only Selection.xaml has a tab template, and no view gives its tabs a header template.</summary>
    [Fact]
    public void NoViewHasATabOfItsOwn()
    {
        var offenders = new List<string>();
        foreach (var (file, document) in Views().Where(v => !v.File.EndsWith("Selection.xaml", StringComparison.Ordinal)))
        {
            offenders.AddRange(document.Descendants(P + "ControlTemplate").Where(t => (string?)t.Attribute("TargetType") == "TabItem").Select(t => $"{file}: {Owner(t)}"));
            offenders.AddRange(document.Descendants(P + "Style").Where(s => (string?)s.Attribute("TargetType") == "TabItem")
                .Where(s => s.Elements(P + "Setter").Any(x => (string?)x.Attribute("Property") is "HeaderTemplate" or "Template")).Select(s => $"{file}: {Owner(s)}"));
        }

        Assert.True(offenders.Count == 0, "These views have a tab of their own: " + string.Join(", ", offenders));
    }

    /// <summary>The page of a tab takes the whole room of the tab control (Q-298 review: a tab style without the content alignment shrank every page).</summary>
    [Fact]
    public void ThePageOfASharedTabTakesTheWholeRoomOfTheTabControl()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var page = new Border();
            var tabs = new System.Windows.Controls.TabControl();
            tabs.Items.Add(new TabItem { Header = "Properties", Content = page });
            var window = new Window { Width = 800, Height = 600, Content = tabs };
            Show(window);
            try
            {
                Settle(window);
                Assert.True(page.ActualWidth >= tabs.ActualWidth - 24 && page.ActualHeight >= tabs.ActualHeight - 60,
                    $"The page is {page.ActualWidth:0} x {page.ActualHeight:0} in a tab control of {tabs.ActualWidth:0} x {tabs.ActualHeight:0}.");
            }
            finally { window.Close(); }
        });
    }

    /// <summary>The line under the chosen tab has the selection blue of the palette in both themes, not the accent brush of the library, which is white in the dark theme.</summary>
    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheLineUnderTheChosenTabIsTheSelectionBlue(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var tabs = new System.Windows.Controls.TabControl();
            tabs.Items.Add(new TabItem { Header = "Properties" });
            var window = new Window { Width = 400, Height = 200, Content = tabs };
            Show(window);
            try
            {
                Settle(window);
                var line = Descendants((TabItem)tabs.Items[0]).OfType<Border>().Single(b => b.Name == "TabHeaderUnderline");
                Assert.Equal((Color)Palette(theme)["MkAccentColor"], ((SolidColorBrush)line.Background).Color);
            }
            finally { window.Close(); }
        });
    }

    /// <summary>
    /// A test cannot turn on a contrast theme of Windows, so this reads the triggers: the chosen tab, and the cells and the status of a checked package row, take the
    /// system text color of the highlight.
    /// </summary>
    [Theory]
    [InlineData("Selection.xaml", "SelectionTabItem", "Self")]
    [InlineData("PackagesPage.xaml", "PackageCell", null)]
    [InlineData("PackagesPage.xaml", "StatusText", null)]
    public void InAContrastThemeTheTextOnTheSelectionTakesTheSystemColor(string file, string key, string? source)
    {
        var style = Views().Single(v => Path.GetFileName(v.File) == file).Document.Descendants(P + "Style").Single(s => (string?)s.Attribute(X + "Key") == key);
        var selected = source is null ? "{Binding IsSelected}" : $"{{Binding IsSelected, RelativeSource={{RelativeSource {source}}}}}";

        Assert.Contains(style.Descendants(P + "MultiDataTrigger"), trigger =>
        {
            var conditions = trigger.Descendants(P + "Condition").Select(c => (string?)c.Attribute("Binding")).ToList();
            return conditions.Contains("{Binding Path=(SystemParameters.HighContrast)}") && conditions.Contains(selected)
                && trigger.Elements(P + "Setter").Any(s => (string?)s.Attribute("Property") == "Foreground" && (string?)s.Attribute("Value") == "{DynamicResource SelectionTextBrush}");
        });
    }

    private sealed class Node(string text, params Node[] children)
    {
        public string Text { get; } = text;
        public Node[] Children { get; } = children;
        public override string ToString() => Text;
    }

    private void AssertSelection(FrameworkElement item, FrameworkElement column, string name, Color fill)
    {
        var face = Descendants(item).OfType<Border>().First(b => b.Name is "Face" or "DGR_Border");
        var pill = Descendants(item).OfType<Rectangle>().First(r => r.Name is "ActiveRectangle" or "Bar");
        var painted = ((SolidColorBrush)face.Background).Color;
        _output.WriteLine($"{name}: fill {painted}, radius {face.CornerRadius.TopLeft}, selection {face.ActualWidth:0.0} of column {column.ActualWidth:0.0}, pill {pill.ActualWidth} x {pill.ActualHeight}");
        Assert.True(painted == fill, $"{name}: the selection is {painted}, not {fill}.");
        Assert.Equal(new CornerRadius(4), face.CornerRadius);
        Assert.True(pill.IsVisible, $"{name}: no pill.");
        Assert.Equal(3, pill.ActualWidth, 0.5);
        Assert.Equal(16, pill.ActualHeight, 0.5);
        Assert.True(Math.Abs(face.ActualWidth - column.ActualWidth) <= 2.5, $"{name}: the selection is {face.ActualWidth:0.0} px wide in a column of {column.ActualWidth:0.0} px.");
    }

    public static TheoryData<ApplicationTheme, bool> Themes => new()
    {
        { ApplicationTheme.Light, false }, { ApplicationTheme.Dark, false }, { ApplicationTheme.Light, true }, { ApplicationTheme.Dark, true }
    };

    /// <summary>The lists, trees and grids that take their selection from the implicit and shared styles, with the resources of App.xaml.</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void AListATreeAndTheGridsShowOneSelectionOverTheWholeColumn(ApplicationTheme theme, bool contrast)
    {
        WithApplication(theme, () =>
        {
            var mock = new ResourceDictionary { Source = new Uri("pack://application:,,,/ApplicationPackagerUI;component/Views/Styles/Mock.xaml", UriKind.Absolute) };
            var list = new ListBox { ItemsSource = new[] { "First", "Second" } };
            var tree = new TreeView
            {
                ItemsSource = new[] { new Node("Folder", new Node("A collection with a long name of its own")) },
                ItemTemplate = new HierarchicalDataTemplate { ItemsSource = new System.Windows.Data.Binding("Children") }
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);
            DataGrid Grid_(Style? style)
            {
                var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { "First", "Second" }, HeadersVisibility = DataGridHeadersVisibility.Column };
                if (style is not null) grid.Style = style;
                grid.Columns.Add(new DataGridTextColumn { Binding = new System.Windows.Data.Binding("."), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
                return grid;
            }
            var plain = Grid_(null);
            var mockGrid = Grid_((Style)mock["Mk.Grid"]);
            var panel = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            foreach (var control in new FrameworkElement[] { list, tree, plain, mockGrid }) panel.Children.Add(control);
            var window = new Window { Width = 1600, Height = 300, WindowStyle = WindowStyle.None, Content = panel };
            Show(window);
            try
            {
                ThemeApplier.ApplyContrastSelection(contrast);
                Settle(window);
                var fill = contrast ? SystemColors.HighlightColor : (Color)Palette(theme)["SelectionColor"];
                list.SelectedIndex = 0;
                plain.SelectedIndex = 0;
                mockGrid.SelectedIndex = 0;
                var folder = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromIndex(0);
                folder.IsExpanded = true;
                Settle(window);
                var child = (TreeViewItem)folder.ItemContainerGenerator.ContainerFromIndex(0);
                child.IsSelected = true;
                Settle(window);

                var where = $"{theme}{(contrast ? " high contrast" : "")}";
                AssertSelection((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0), list, $"{where} list", fill);
                AssertSelection(child, tree, $"{where} tree, second level", fill);
                AssertSelection((DataGridRow)plain.ItemContainerGenerator.ContainerFromIndex(0), plain, $"{where} grid", fill);
                AssertSelection((DataGridRow)mockGrid.ItemContainerGenerator.ContainerFromIndex(0), mockGrid, $"{where} mock grid", fill);
                if (contrast)
                {
                    var block = Descendants((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)).OfType<TextBlock>().First();
                    Assert.Equal(SystemColors.HighlightTextColor, ((SolidColorBrush)block.Foreground).Color);
                    var chevron = Descendants(child).OfType<System.Windows.Shapes.Path>().First(p => p.Name == "Chevron");
                    Assert.Equal(SystemColors.HighlightTextColor, ((SolidColorBrush)chevron.Stroke).Color);
                    // A second change of the contrast theme puts new brushes in place.
                    var before = Application.Current.Resources["SelectionFillBrush"];
                    ThemeApplier.ApplyContrastSelection(true);
                    Assert.NotSame(before, Application.Current.Resources["SelectionFillBrush"]);
                }
            }
            finally
            {
                ThemeApplier.ApplyContrastSelection(false);
                window.Close();
            }
        });
    }

    private static ServiceProvider MainWindowServices()
    {
        var services = new ServiceCollection().AddPackagerServices().AddSidebar();
        Wpf.Ui.DependencyInjection.ServiceCollectionExtensions.AddNavigationViewPageProvider(services);
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<Wpf.Ui.INavigationService, Wpf.Ui.NavigationService>();
        services.AddSingleton<Wpf.Ui.ISnackbarService, Wpf.Ui.SnackbarService>();
        services.AddSingleton<Wpf.Ui.IContentDialogService, Wpf.Ui.ContentDialogService>();
        services.AddSingleton<MainWindow>();
        foreach (var type in new[] { typeof(PackagesPage), typeof(AddAppPage), typeof(AddFilePage), typeof(SettingsPage),
                     typeof(DetectionTesterPage), typeof(MaintenanceWindowsPage), typeof(CollectionCompliancePage), typeof(InstallerAnalysisPage),
                     typeof(DeploymentHelperPage), typeof(DpContentManagerPage), typeof(PivotsScriptsPage), typeof(SiteHygienePage) })
            services.AddSingleton(type, _ => new System.Windows.Controls.Page { Tag = type });
        return services.BuildServiceProvider();
    }

    /// <summary>Every sidebar entry of the real main window at the work area of a 1080p display, in the heavier text of the current entry.</summary>
    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void EverySidebarNameStandsInsideItsSelectionAndTheSidebarKeepsItsWidth(ApplicationTheme theme)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsService.SettingsPath)!);
        File.WriteAllText(SettingsService.SettingsPath, """{ "FirstRunCompleted": true, "WindowWidth": 1920, "WindowHeight": 1032, "PaneOpen": true }""");
        StaTestHelper.Run(() =>
        {
            using var provider = MainWindowServices();
            var window = provider.GetRequiredService<MainWindow>();
            window.Left = -32000;
            window.Top = -32000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = theme });
            window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            window.Resources.MergedDictionaries.Add(Palette(theme));
            ApplicationHostService.ShowMainWindow(window);
            Settle(window);
            var navigation = window.GetNavigation();
            var pane = (FrameworkElement)navigation.Template.FindName("Pane", navigation);
            var width = pane.ActualWidth;
            var entries = navigation.MenuItems.OfType<NavigationViewItem>().Concat(navigation.FooterMenuItems.OfType<NavigationViewItem>()).ToList();
            Assert.Contains(entries, e => (string)e.Content == "Collection and Compliance");
            Assert.Contains(entries, e => (string)e.Content == "Settings");
            foreach (var entry in entries)
            {
                ApplicationPackagerUI.Controls.Mock.Mk.SetIsCurrent(entry, true);
                Settle(window);
                var face = (Border)entry.Template.FindName("Face", entry);
                var label = Descendants((DependencyObject)entry.Template.FindName("Label", entry)).OfType<TextBlock>().Single();
                Assert.Equal(FontWeights.SemiBold, label.FontWeight);
                var faceRight = face.TranslatePoint(new Point(face.ActualWidth, 0), pane).X;
                var labelRight = label.TranslatePoint(new Point(TextEnd(label), 0), pane).X;
                _output.WriteLine($"{theme} sidebar '{entry.Content}': pane {pane.ActualWidth:0.0}, selection ends {faceRight:0.0}, label ends {labelRight:0.0}, padding {faceRight - labelRight:0.0}");
                Assert.True(faceRight - labelRight >= LabelPadding, $"'{entry.Content}': the name ends {faceRight - labelRight:0.0} px before the edge of its selection.");
                Assert.True(pane.ActualWidth - 1 - labelRight >= LabelPadding, $"'{entry.Content}': the name stands {pane.ActualWidth - 1 - labelRight:0.0} px before the separator.");
                Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(label));
                Assert.Equal(width, pane.ActualWidth, 0.5);
                ApplicationPackagerUI.Controls.Mock.Mk.SetIsCurrent(entry, false);
            }
        });
    }

    /// <summary>The names of the Workbench sections, each selected in turn.</summary>
    [Fact]
    public void EveryWorkbenchSectionNameStandsInsideItsSelection()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var viewModel = new WorkbenchWindowViewModel(null!, null!, null!, null!);
            // The window without its constructor, as in WindowGridRowsMoreTests: the constructor and the handlers of the window need the services of the app.
            var source = (WorkbenchWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WorkbenchWindow));
            typeof(WorkbenchWindow).BaseType!.GetConstructor(Type.EmptyTypes)!.Invoke(source, null);
            source.InitializeComponent();
            var content = (FrameworkElement)source.Content;
            source.Content = null;
            content.DataContext = viewModel;
            var window = new Window { Resources = source.Resources, Width = 1920, Height = 1032, WindowStyle = WindowStyle.None, Content = content };
            Show(window);
            try
            {
                Settle(window);
                var sections = (ListBox)source.FindName("lstSections");
                for (var i = 0; i < sections.Items.Count; i++)
                {
                    sections.SelectedIndex = i;
                    Settle(window);
                    var item = (ListBoxItem)sections.ItemContainerGenerator.ContainerFromIndex(i);
                    AssertNameInside(item, $"section '{sections.Items[i]}'");
                }
            }
            finally { window.Close(); }
        });
    }

    /// <summary>Where the text of a block ends: a block that stretches is wider than its text.</summary>
    private static double TextEnd(TextBlock block) => block.DesiredSize.Width - block.Margin.Left - block.Margin.Right;

    private void AssertNameInside(FrameworkElement item, string name)
    {
        var face = Descendants(item).OfType<Border>().First(b => b.Name == "Face");
        var label = Descendants(item).OfType<TextBlock>().First(t => t.IsVisible && t.Text.Length > 0);
        var padding = face.ActualWidth - label.TranslatePoint(new Point(TextEnd(label), 0), face).X;
        _output.WriteLine($"{name}: selection {face.ActualWidth:0.0}, padding {padding:0.0}");
        Assert.True(padding >= LabelPadding, $"{name}: the name ends {padding:0.0} px before the edge of its selection.");
    }

    [Theory]
    [InlineData("WD.TabItem")]
    [InlineData("WD.ObjectTab")]
    [InlineData("SelectionTabItem")]
    public void ATabKeepsItsWidthWhenItsTextTurnsHeavier(string key)
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var dictionary = key == "SelectionTabItem" ? "Selection" : "Mock.WebDeploy";
            var styles = new ResourceDictionary { Source = new Uri($"pack://application:,,,/ApplicationPackagerUI;component/Views/Styles/{dictionary}.xaml", UriKind.Absolute) };
            System.Windows.Controls.Primitives.Selector selector = key != "WD.ObjectTab" ? new System.Windows.Controls.TabControl() : new ListBox();
            foreach (var name in new[] { "Maintenance Windows", "Requirements and Variants" })
            {
                System.Windows.Controls.Control tab = key != "WD.ObjectTab" ? new TabItem { Header = name } : new ListBoxItem { Content = name };
                tab.Style = (Style)styles[key];
                selector.Items.Add(tab);
            }
            var window = new Window { Width = 900, Height = 300, Content = selector };
            Show(window);
            try
            {
                selector.SelectedIndex = 0;
                Settle(window);
                var tabs = selector.Items.OfType<System.Windows.Controls.Control>().ToList();
                var before = tabs.Select(t => t.ActualWidth).ToList();
                selector.SelectedIndex = 1;
                Settle(window);
                for (var i = 0; i < tabs.Count; i++) Assert.Equal(before[i], tabs[i].ActualWidth, 1.0);
            }
            finally { window.Close(); }
        });
    }
}
