using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;
using Xunit.Abstractions;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using CheckBox = System.Windows.Controls.CheckBox;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-253: the Product Filters list of the app (the Catalog window, where an admin shows and hides applications) has compact rows (decision D-20: 28 to 32 px).
/// The test measures the real window at the work area of a maximized window on a 1080p display (1920x1032): the height of an application row, the height of a
/// vendor row, and how many whole rows the list shows. The numbers go to the test output and, when APD_MEASUREMENTS_FILE names a file, to that file.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ProductFiltersDensityTests(ITestOutputHelper output)
{
    /// <summary>The work area of a maximized window on a 1080p display at 100 percent (decision D-20).</summary>
    public const double WorkAreaHeight = 1032;

    /// <summary>The row of the Product Filters list and of the application grid (decision D-108).</summary>
    public const double CompactRow = 28;

    /// <summary>The most that a row of a list may take, including its margin (decision D-20: rows of 28 to 32 px).</summary>
    public const double MostRowPitch = 32;

    /// <summary>The least that a row may take (WCAG 2.5.8 pointer target of 24 px; the vault page accessibility).</summary>
    public const double LeastRowPitch = 24;

    /// <summary>The list of the test follows the shape of the catalog (327 applications of 200 vendors, most vendors with one application): 45 vendors with one application and 15 with five.</summary>
    private const int SingleVendors = 45;
    private const int MultiVendors = 15;
    private const int AppsPerMultiVendor = 5;

    /// <summary>The check mark and the chevron of a control are glyphs of an icon font (private use area), not text.</summary>
    public static bool IsGlyph(string text) => text.All(c => c >= '\uE000' && c <= '\uF8FF');

    private void Record(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable(PackagesGridRowCountTests.MeasurementsVariable) is { Length: > 0 } file)
            File.AppendAllText(file, line + Environment.NewLine);
    }

    private static IReadOnlyList<PackagerInfo> Packagers()
    {
        var list = new List<PackagerInfo>();
        for (var v = 1; v <= SingleVendors + MultiVendors; v++)
            for (var a = 1; a <= (v <= SingleVendors ? 1 : AppsPerMultiVendor); a++)
                list.Add(new PackagerInfo { Uid = $"v{v}a{a}", Vendor = $"Vendor {v:00}", Application = $"Application {v:00}-{a}", Script = $"v{v}a{a}.json", IsJsonDefined = true });
        return list;
    }

    private static CatalogViewModel Catalog() =>
        new(new CatalogServices(
            LoadSettings: () => new AppSettings(),
            SaveSettings: _ => { },
            LoadPackagers: () => Task.FromResult<IReadOnlyList<PackagerInfo>?>(Packagers()),
            RefreshGrid: () => Task.CompletedTask,
            ShowSaved: _ => { },
            Log: _ => { }));

    private static Rect Bounds(FrameworkElement element, UIElement ancestor) => element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    /// <summary>The heights that the Catalog window gives its rows, and the whole rows and applications of the list in view.</summary>
    private sealed record Measured(double AppRowPitch, double GroupRowHeight, double SingleRowHeight, double Viewport, int RowsInView, int ApplicationsInView, double ListHeight, List<string> NonNormalText)
    {
        public double SingleOrGroupRow => double.IsNaN(SingleRowHeight) ? GroupRowHeight : SingleRowHeight;
    }

    private static Measured Measure(CatalogWindow window)
    {
        var scroll = ById<ScrollViewer>(window, "scrollCatalog");
        var content = (FrameworkElement)scroll.Content;
        var viewport = scroll.ViewportHeight;
        bool Whole(FrameworkElement element) { var b = Bounds(element, scroll); return b.Top >= -0.5 && b.Bottom <= viewport + 0.5; }

        // A group row is the header of a vendor with several applications; a single row is a vendor with one application (one row).
        var groups = Descendants(window).OfType<Expander>().Where(e => e.IsVisible).ToList();
        var singles = groups.Where(e => ((ApplicationPackagerUI.Models.VendorGroup)e.DataContext).IsSingle).ToList();
        var multis = groups.Except(singles).ToList();
        FrameworkElement Header(Expander e) => Descendants(e).OfType<ToggleButton>().First();

        var appRows = Descendants(window).OfType<CheckBox>().Where(c => c.Content is string && c.IsVisible).Select(c => (FrameworkElement)c.Parent).ToList();
        Assert.True(appRows.Count >= 3 && singles.Count > 0 && multis.Count > 0, $"The list has {appRows.Count} application rows, {singles.Count} single rows and {multis.Count} group rows.");
        var pitch = Bounds(appRows[1], scroll).Top - Bounds(appRows[0], scroll).Top;

        var rowsInView = singles.Count(e => Whole(Header(e))) + multis.Count(e => Whole(Header(e))) + appRows.Count(Whole);
        var applicationsInView = singles.Count(e => Whole(Header(e))) + appRows.Count(Whole);
        var weights = Descendants(scroll).OfType<TextBlock>().Where(t => t.IsVisible && !string.IsNullOrEmpty(t.Text) && !IsGlyph(t.Text) && t.FontWeight != FontWeights.Normal).Select(t => $"{t.Text} {t.FontWeight}")
            .Concat(Descendants(scroll).OfType<CheckBox>().Where(c => c.IsVisible && c.FontWeight != FontWeights.Normal).Select(c => $"check box {c.FontWeight}")).ToList();
        return new Measured(pitch, Header(multis[0]).ActualHeight, Header(singles[0]).ActualHeight, viewport, rowsInView, applicationsInView, content.ActualHeight, weights);
    }

    private static CatalogWindow Open(ApplicationTheme theme, double height)
    {
        var window = new CatalogWindow(Catalog()) { Width = 1920, Height = height };
        window.Left = -32000;
        window.Top = -32000;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Show();
        // The list is read in the background; wait for the rows.
        StaTestHelper.PumpUntil(() => Descendants(window).OfType<CheckBox>().Any(c => c.Content is string), TimeSpan.FromSeconds(30));
        Settle(window);
        return window;
    }

    /// <summary>The applications that the list showed in the window of the work area before Q-253, with the data of this test (measured on CLIENT01 on 2026-12-21).</summary>
    public const int ApplicationsInViewBefore = 6;

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheProductFiltersRowsAreCompactAndTheListShowsMoreThanTwiceTheOldApplications(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var window = Open(theme, WorkAreaHeight);
            try
            {
                var m = Measure(window);
                Record(string.Create(CultureInfo.InvariantCulture,
                    $"Product Filters {theme} at 1920x{WorkAreaHeight}: application row of a vendor group {m.AppRowPitch:0.#} px, group row {m.GroupRowHeight:0.#} px, row of a vendor with one application {m.SingleRowHeight:0.#} px, "
                    + $"list {m.Viewport:0} px high, {m.RowsInView} whole rows in view, {m.ApplicationsInView} applications in view."));

                Assert.InRange(m.AppRowPitch, CompactRow - 0.5, CompactRow + 0.5);
                Assert.InRange(m.GroupRowHeight, CompactRow - 0.5, CompactRow + 0.5);
                Assert.InRange(m.SingleRowHeight, CompactRow - 0.5, CompactRow + 0.5);
                Assert.True(m.NonNormalText.Count == 0, "Text of a row that is not regular weight: " + string.Join(", ", m.NonNormalText));
                Assert.True(m.ApplicationsInView >= 2 * ApplicationsInViewBefore, $"{m.ApplicationsInView} applications in view; before the change the list showed {ApplicationsInViewBefore}.");
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void AClickOnTheNameOfAVendorWithOneApplicationToggles()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            var window = Open(ApplicationTheme.Light, WorkAreaHeight);
            try
            {
                var viewModel = (CatalogViewModel)window.DataContext;
                var single = viewModel.VendorGroups.First(g => g.IsSingle);
                var row = Descendants(window).OfType<StackPanel>().First(p => ReferenceEquals(p.Tag, single) && p.IsVisible);
                var app = single.Apps[0];
                Assert.True(app.IsVisible);
                row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = row });
                Settle(window);
                Assert.False(app.IsVisible);
            }
            finally { window.Close(); }
        });
    }
}

/// <summary>Q-253, decision D-108: the rows of the application grid of the Packages page are 28 px high and their titles are regular weight.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PackagesGridRowDensityTests(ITestOutputHelper output)
{
    private static System.Windows.Controls.DataGridRow FindRow(DependencyObject element)
    {
        while (element is not System.Windows.Controls.DataGridRow) element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        return (System.Windows.Controls.DataGridRow)element;
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheRowsAre28PxHighTheTitlesAreRegularWeightAndTheTextIsNotClipped(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var page = AppPackagerFitTests.Create(300, out _);
            var window = new Window { Width = 1920 - 230, Height = ProductFiltersDensityTests.WorkAreaHeight - 48, WindowStyle = WindowStyle.None, Content = page };
            Show(window);
            try
            {
                Settle(window);
                var grid = (System.Windows.Controls.DataGrid)page.FindName("PackagerGrid");
                var rows = Descendants(grid).OfType<System.Windows.Controls.DataGridRow>().Where(r => r.ActualHeight > 0).ToList();
                var presenter = Descendants(grid).OfType<ScrollContentPresenter>().First();
                var whole = rows.Count(r => { var b = r.TransformToAncestor(presenter).TransformBounds(new Rect(r.RenderSize)); return b.Top >= -0.5 && b.Bottom <= presenter.ActualHeight + 0.5; });
                var line = string.Create(CultureInfo.InvariantCulture, $"Packages grid {theme} at 1920x{ProductFiltersDensityTests.WorkAreaHeight}: row {rows.Max(r => r.ActualHeight):0.#} px, {whole} whole rows in view.");
                output.WriteLine(line);
                if (Environment.GetEnvironmentVariable(PackagesGridRowCountTests.MeasurementsVariable) is { Length: > 0 } file) File.AppendAllText(file, line + Environment.NewLine);

                Assert.All(rows, r => Assert.InRange(r.ActualHeight, ProductFiltersDensityTests.CompactRow - 0.5, ProductFiltersDensityTests.CompactRow + 0.5));
                var titles = Descendants(grid).OfType<TextBlock>().Where(t => t.Text.StartsWith("Contoso Application", StringComparison.Ordinal) && t.IsVisible).ToList();
                Assert.NotEmpty(titles);
                Assert.All(titles, t => Assert.Equal(FontWeights.Normal, t.FontWeight));
                // The text of a title fits in its row, and no text of a cell is bold.
                foreach (var cell in Descendants(grid).OfType<System.Windows.Controls.DataGridCell>().Where(c => c.IsVisible))
                {
                    var row = FindRow(cell);
                    foreach (var text in Descendants(cell).OfType<TextBlock>().Where(x => x.IsVisible && !string.IsNullOrEmpty(x.Text) && !ProductFiltersDensityTests.IsGlyph(x.Text) && x.ActualHeight > 0))
                    {
                        var at = text.TransformToAncestor(row).TransformBounds(new Rect(text.RenderSize));
                        Assert.True(at.Top >= -0.5 && at.Bottom <= row.ActualHeight + 0.5, $"'{text.Text}' lies at {at.Top:0.#} to {at.Bottom:0.#} px of a row of {row.ActualHeight:0.#} px.");
                    }
                }
                var bold = Descendants(grid).OfType<System.Windows.Controls.DataGridCell>().SelectMany(c => Descendants(c).OfType<TextBlock>())
                    .Where(t => t.IsVisible && !string.IsNullOrEmpty(t.Text) && !ProductFiltersDensityTests.IsGlyph(t.Text) && t.FontWeight.ToOpenTypeWeight() > FontWeights.SemiBold.ToOpenTypeWeight() && t.FontSize > 10).Select(t => t.Text).Distinct().ToList();
                Assert.True(bold.Count == 0, "Bold text in a row: " + string.Join(", ", bold));
            }
            finally { window.Close(); }
        });
    }
}

/// <summary>Q-253: no XAML file or code-behind file of the app sets a row height of a grid or a list above the density of decision D-20 (32 px).</summary>
public sealed class RowHeightSettingsTests
{
    // In XAML: RowHeight="35" or <Setter Property="MinRowHeight" Value="34" />. In code: grid.MinRowHeight = 33; const double LeastRowHeight = 34; e.Row.Height = 37.
    private static readonly System.Text.RegularExpressions.Regex XamlRowSize = new(
        @"(?<name>RowHeight|MinRowHeight)(=""|"" Value="")(?<value>[0-9.]+)""", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex CodeRowSize = new(
        @"(?<name>(Min|Least)?RowHeight|\.Row\.Height)\s*=\s*(?<value>[0-9]+(\.[0-9]+)?)\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static IEnumerable<string> Offenders(string pattern, System.Text.RegularExpressions.Regex rule)
    {
        var root = Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");
        var skip = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).Where(f => !f.Contains(skip)))
            foreach (var line in File.ReadLines(file).Select((text, i) => (text, i)))
                foreach (System.Text.RegularExpressions.Match m in rule.Matches(line.text))
                    if (double.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture) > ProductFiltersDensityTests.MostRowPitch)
                        yield return $"{Path.GetRelativePath(root, file)}:{line.i + 1} {m.Value}";
    }

    [Fact]
    public void NoGridSetsARowHeightAbove32PxInXaml()
    {
        var offenders = Offenders("*.xaml", XamlRowSize).ToList();
        Assert.True(offenders.Count == 0, "A row height above 32 px: " + string.Join("; ", offenders));
    }

    [Fact]
    public void NoCodeBehindFileSetsARowHeightAbove32Px()
    {
        var offenders = Offenders("*.cs", CodeRowSize).ToList();
        Assert.True(offenders.Count == 0, "A row height above 32 px in code: " + string.Join("; ", offenders));
    }

    [Theory]
    [InlineData("grid.MinRowHeight = 33;", true)]
    [InlineData("private const double LeastRowHeight = 34, LeastTableFrame = 95;", true)]
    [InlineData("e.Row.Height = 37;", true)]
    [InlineData("Matrix.MinRowHeight = 32;", false)]
    [InlineData("gridPlan.MinRowHeight = publish ? 30 : 32;", false)]
    public void TheCodeRuleFindsARowHeightAbove32Px(string line, bool found) =>
        Assert.Equal(found, CodeRowSize.Matches(line).Any(m => double.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture) > ProductFiltersDensityTests.MostRowPitch));
}
