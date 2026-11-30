using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services.OneClick;
using ApplicationPackagerUI.Controls.Mock;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The mark before an application name: every window that draws one shows the icon of the icon pack while the switch is on and the pack has
/// one, and the letters otherwise.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ApplicationMarkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("apd-marks-").FullName;

    public void Dispose() => TestCleanup.DeleteDirectory(_folder);

    private sealed class NoRunner : IOneClickRunner
    {
        public Task<bool> RunAsync(IReadOnlyList<OneClickPlanItem> rows, OneClickRunOptions options, CancellationToken ct) => Task.FromResult(false);
    }

    private List<PackagerInfo> Rows()
    {
        var icons = Directory.CreateDirectory(Path.Combine(_folder, "Icons")).FullName;
        var pixels = new byte[32 * 32 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i + 2], pixels[i + 3]) = (255, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, pixels, 32 * 4)));
        using (var stream = File.Create(Path.Combine(icons, "apd-mark-with-icon.png"))) encoder.Save(stream);
        return new[] { ("u1", "Alpha Tool", "apd-mark-with-icon"), ("u2", "Bravo Tool", "apd-mark-without-icon") }.Select(a =>
        {
            var definition = Path.Combine(_folder, a.Item3 + ".json");
            File.WriteAllText(definition, "{}");
            return new PackagerInfo { Uid = a.Item1, Application = a.Item2, IsJsonDefined = true, DefinitionPath = definition };
        }).ToList();
    }

    private static Window Review(List<PackagerInfo> rows, bool several)
    {
        var readiness = new PublishReadiness(new SystemsInUse { ConfigMgr = true, Intune = several, Wsus = several }, true, "MCM", @"\\cm01\share",
            "t", "c", true, "wsus01");
        var plan = PublishPlanner.Plan(rows.Select(r => new PublishPlanApp(r.Uid, r.Application, "1.0", false) { Site = ConfigMgrFact.None }).ToList(),
            readiness.Systems, readiness);
        return new PublishReviewWindow(new PublishReviewViewModel(plan, "") { RowOf = uid => rows.FirstOrDefault(r => r.Uid == uid) });
    }

    private static Window Results(List<PackagerInfo> rows, bool several, bool oneClick)
    {
        var cells = rows.Select(r => (r.Application, new PublishRowResult(r.Uid, "1.0",
            (several ? new[] { "ConfigMgr", "Intune" } : ["ConfigMgr"])
            .Select(s => new PublishDestinationResult(s, PublishDestinationKind.Published, "", "") { Created = true }).ToList()))).ToList();
        return new PublishResultsWindow(new PublishResultsViewModel(cells, false, several ? ["ConfigMgr", "Intune"] : ["ConfigMgr"])
        {
            IsOneClick = oneClick, RowOf = uid => rows.FirstOrDefault(r => r.Uid == uid)
        });
    }

    private Window Plan(List<PackagerInfo> rows) => new OneClickPlanWindow(new OneClickPlanViewModel(new OneClickPlanContext
    {
        Apps = rows.Select(p => (new OneClickApp(p.Uid, p.Application, "Contoso", "2.0", "1.0"), (PackagerInfo?)p)).ToList(),
        Settings = () => new OneClickPlanSettings { Tracked = rows.Select(p => p.Uid).ToList() },
        Action = OneClickActionNames.StageAndPackage,
        ReportFolder = _folder
    }, new NoRunner()), _folder);

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void EveryDialogShowsThePackIconWhileTheSwitchIsOnAndTheLettersOtherwise(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var rows = Rows();
            (string Name, Func<Window> Open)[] dialogs =
            [
                ("the review of one system", () => Review(rows, false)),
                ("the review of several systems", () => Review(rows, true)),
                ("the One Click plan", () => Plan(rows)),
                ("the results of one system", () => Results(rows, false, false)),
                ("the results of several systems", () => Results(rows, true, false)),
                ("the results of One Click", () => Results(rows, false, true)),
            ];
            foreach (var on in new[] { true, false })
            {
                foreach (var row in rows)
                {
                    row.ShowPackIcon = on;
                    row.RefreshIcon();
                }
                foreach (var (name, open) in dialogs)
                {
                    var window = open();
                    Show(window);
                    try
                    {
                        Settle(window);
                        var marks = Descendants(window).OfType<MarkContent>().Where(m => m.IsVisible).ToList();
                        Assert.True(marks.Count == 2, $"{name}: {marks.Count} marks.");
                        foreach (var mark in marks)
                        {
                            var icon = on && mark.Mark!.Letters == PackagesCells.MarkOf("Alpha Tool");
                            Assert.True(mark.Icon.IsVisible == icon && mark.Letters.IsVisible == !icon,
                                $"{name}, switch {(on ? "on" : "off")}, {mark.Mark!.Letters}: icon {mark.Icon.IsVisible}, letters {mark.Letters.IsVisible}.");
                            if (icon) Assert.True(mark.Icon.ActualWidth > 0 && mark.Icon.Source is not null, $"{name}: the icon has no picture.");
                            else Assert.True(mark.Letters.ActualWidth > 0 && mark.Letters.Text.Length == 2, $"{name}: the letters are '{mark.Letters.Text}'.");
                        }
                    }
                    finally { window.Close(); }
                }
            }
        });
    }

    [Fact]
    public void WithTheSwitchOffTheWorkbenchHidesAFileOfThePackAndKeepsAnyOtherIcon()
    {
        var pack = Path.Combine(_folder, "Icons");
        var packed = Path.Combine(pack, "tool.ico");
        var staged = Path.Combine(_folder, "stage", "tool.ico");
        Assert.Equal(packed, ApplicationMarks.Shown(true, packed, pack));
        Assert.Equal("", ApplicationMarks.Shown(false, packed, pack + Path.DirectorySeparatorChar));
        Assert.Equal(staged, ApplicationMarks.Shown(false, staged, pack));
        Assert.Equal(packed, ApplicationMarks.Shown(false, packed, null));
        Assert.Equal("", ApplicationMarks.Shown(false, "", pack));
    }
}
