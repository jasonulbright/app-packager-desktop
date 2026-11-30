using System.Windows.Threading;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerUI.Views.Windows;

public partial class HygieneImportWindow
{
    /// <summary>The most plan lines the box shows; more lines scroll.</summary>
    public const int PlanLines = 12;

    public HygieneImportWindow(HygieneImportViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        viewModel.CloseRequested += (_, _) => Close();
        ContentRendered += (_, _) => txtImportPlan.Focus();
        // The window can be resized; it does not get lower than its content, so the buttons stay in view. A narrower window wraps the
        // texts to more lines, so the height is taken again after each change of a row.
        foreach (var row in ((System.Windows.Controls.Grid)Content).Children.OfType<System.Windows.FrameworkElement>())
            row.SizeChanged += (_, _) => Dispatcher.BeginInvoke(KeepContentInView, DispatcherPriority.Loaded);
        txtImportPlan.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) FitPlan();
        };
        Loaded += (_, _) => FitPlan();
    }

    private void KeepContentInView()
    {
        var rows = (System.Windows.Controls.Grid)Content;
        // The rows size to their content, so their desired heights are the height that the content needs.
        var needed = rows.Children.OfType<System.Windows.FrameworkElement>().GroupBy(System.Windows.Controls.Grid.GetRow)
            .Sum(row => row.Max(element => element.DesiredSize.Height));
        if (needed > 0 && Math.Abs(needed - MinHeight) > 0.5) MinHeight = needed;
    }

    /// <summary>The box shows every line of the plan up to <see cref="PlanLines"/> whole lines, from the laid-out line height; more lines scroll.</summary>
    private void FitPlan()
    {
        if (!WholeLines.IsMeasured(txtImportPlan))
        {
            WholeLines.WhenMeasured(box: txtImportPlan, fit: FitPlan);
            return;
        }
        var height = WholeLines.BoxHeight(box: txtImportPlan, lines: Math.Min(PlanLines, WholeLines.LineCount(txtImportPlan)));
        if (Math.Abs(height - txtImportPlan.MaxHeight) > 0.5) txtImportPlan.MaxHeight = height;
    }
}