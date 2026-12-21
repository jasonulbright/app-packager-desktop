using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Appearance;
using Xunit.Abstractions;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using ListView = System.Windows.Controls.ListView;
using TreeView = System.Windows.Controls.TreeView;
using DataGrid = System.Windows.Controls.DataGrid;
using DataGridRow = System.Windows.Controls.DataGridRow;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-253, the whole class: every list, tree and grid of the app has compact rows (decision D-20: 28 to 32 px at 14 pt). The test builds each kind of list with the
/// resources that App.xaml merges and with one line of text in each row, and measures the row that the control makes. The kinds are the item containers that the pages
/// use without a template of their own, so a page that adds a list of such a kind gets the density from the style and not from its own sizes. The numbers go to the test
/// output and, when APD_MEASUREMENTS_FILE names a file, to that file.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ListItemDensityTests(ITestOutputHelper output)
{
    private const string DropDownStyles = "pack://application:,,,/ApplicationPackagerUI;component/Views/Styles/DropDowns.xaml";
    private const string SelectableRowStyles = "pack://application:,,,/ApplicationPackagerUI;component/Views/Styles/SelectableRows.xaml";

    private void Record(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable(PackagesGridRowCountTests.MeasurementsVariable) is { Length: > 0 } file)
            File.AppendAllText(file, line + Environment.NewLine);
    }

    private static readonly string[] Lines = ["First line", "Second line", "Third line", "Fourth line"];

    /// <summary>Shows a window with one list, lets it lay out, and returns the height of the rows it made.</summary>
    private static List<double> Heights(FrameworkElement list, Func<FrameworkElement, IEnumerable<FrameworkElement>> rows)
    {
        var window = new Window
        {
            Width = 600, Height = 400, WindowStyle = WindowStyle.None, Content = list,
            Resources = { MergedDictionaries = { new ResourceDictionary { Source = new Uri(SelectableRowStyles, UriKind.Absolute) }, new ResourceDictionary { Source = new Uri(DropDownStyles, UriKind.Absolute) } } }
        };
        Show(window);
        try
        {
            Settle(window);
            return rows(list).Select(r => r.ActualHeight).ToList();
        }
        finally { window.Close(); }
    }

    private static IEnumerable<FrameworkElement> Containers(ItemsControl list) =>
        list.Items.Cast<object>().Select(i => (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(i));

    public static TheoryData<string> Kinds() => new()
    {
        "ListBoxItem of the theme", "ListBoxItem, SelectableListItem", "TreeViewItem of the theme", "ComboBoxItem of the theme",
        "DataGridRow of DataGrid", "DataGridRow of ui:DataGrid"
    };

    private static readonly Dictionary<string, double> Expected = new()
    {
        ["ListBoxItem of the theme"] = 29, ["ListBoxItem, SelectableListItem"] = 28, ["TreeViewItem of the theme"] = 27, ["ComboBoxItem of the theme"] = 31,
        ["DataGridRow of DataGrid"] = 28, ["DataGridRow of ui:DataGrid"] = 28
    };

    private static List<double> Measure(string kind) => kind switch
    {
        "ListBoxItem of the theme" => Heights(new ListBox { ItemsSource = Lines }, l => Containers((ItemsControl)l)),
        "ListBoxItem, SelectableListItem" => Heights(
            new ListBox { ItemsSource = Lines, ItemContainerStyle = (Style)new ResourceDictionary { Source = new Uri(SelectableRowStyles, UriKind.Absolute) }["SelectableListItem"] },
            l => Containers((ItemsControl)l)),
        "TreeViewItem of the theme" => Heights(new TreeView { ItemsSource = Lines }, l => Containers((ItemsControl)l)),
        "ComboBoxItem of the theme" => OpenComboBox(),
        "DataGridRow of DataGrid" => Heights(OneColumnGrid(new DataGrid()), l => Descendants(l).OfType<DataGridRow>()),
        "DataGridRow of ui:DataGrid" => Heights(OneColumnGrid(new Wpf.Ui.Controls.DataGrid()), l => Descendants(l).OfType<DataGridRow>()),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static DataGrid OneColumnGrid(DataGrid grid)
    {
        grid.AutoGenerateColumns = false;
        grid.IsReadOnly = true;
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding(".") });
        grid.ItemsSource = Lines;
        return grid;
    }

    private static List<double> OpenComboBox()
    {
        var box = new ComboBox { ItemsSource = Lines, SelectedIndex = 0, VerticalAlignment = VerticalAlignment.Top, Width = 200 };
        var window = new Window { Width = 600, Height = 400, WindowStyle = WindowStyle.None, Content = box, Resources = { MergedDictionaries = { new ResourceDictionary { Source = new Uri(DropDownStyles, UriKind.Absolute) } } } };
        Show(window);
        try
        {
            box.IsDropDownOpen = true;
            Settle(window);
            StaTestHelper.PumpUntil(() => Containers(box).All(c => c is not null && c.ActualHeight > 0), TimeSpan.FromSeconds(10));
            return Containers(box).Select(c => c.ActualHeight).ToList();
        }
        finally { box.IsDropDownOpen = false; window.Close(); }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKindOfListHasRowsOfTheDensityOfD20(string kind)
    {
        var failures = new List<string>();
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
        {
            WithApplication(theme, () =>
            {
                var heights = Measure(kind);
                var line = string.Create(CultureInfo.InvariantCulture, $"Row of a list, {kind}, {theme}: {string.Join(", ", heights.Select(h => h.ToString("0.#", CultureInfo.InvariantCulture)))} px.");
                Record(line);
                // The height that the style gives: the item containers that the app styles give a row of one line.
                if (heights.Count != Lines.Length || heights.Any(h => Math.Abs(h - Expected[kind]) > 0.5)) failures.Add(line);
            });
        }
        Assert.True(failures.Count == 0, "A row is not the height of its style: " + string.Join(" ", failures));
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheLogWindowLinesAreOneRowOfTheDensityEach(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            AppPackagerFitTests.Create(0, out var viewModel);
            viewModel.LogText = "first line";
            for (var i = 2; i <= 6; i++) viewModel.AppendLog("line " + i);
            var window = new ApplicationPackagerUI.Views.Windows.LogWindow(viewModel) { Width = 900, Height = 600 };
            Show(window);
            try
            {
                Settle(window);
                var list = ById<ListBox>(window, "lstLog");
                var heights = Containers(list).Where(c => c is not null).Select(c => c.ActualHeight).ToList();
                Record(string.Create(CultureInfo.InvariantCulture, $"Row of a list, Log window line, {theme}: {string.Join(", ", heights.Select(h => h.ToString("0.#", CultureInfo.InvariantCulture)))} px."));
                Assert.True(heights.Count >= 5);
                Assert.All(heights, h => Assert.InRange(h, ProductFiltersDensityTests.LeastRowPitch, ProductFiltersDensityTests.MostRowPitch));
            }
            finally { window.Close(); }
        });
    }
}
