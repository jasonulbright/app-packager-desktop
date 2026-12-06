using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ApplicationPackagerUI.Helpers;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, run-time part of the tip rule. The scan of <see cref="TooltipRuleTests"/> reads text; these tests read what WPF does with the
/// tip: a bound tip with no text, and a tip on a control that is off.
/// </summary>
public sealed class TooltipRuntimeTests
{
    private static object Convert(object? value, string? parameter) =>
        TipTextConverter.Instance.Convert(value, typeof(object), parameter, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ABoundTipWithNoTextGivesTheDefault(string? bound) =>
        Assert.Equal("Opens the editor.", Convert(bound, "Opens the editor."));

    [Fact]
    public void ABoundTipWithTextKeepsItsText() =>
        Assert.Equal("The schedule is not held.", Convert("The schedule is not held.", "Opens the editor."));

    [Fact]
    public void AFormatTipPutsTheTextInPlaceOfThePlaceholderAndNeverGivesAnEmptyText()
    {
        Assert.Equal("Edit Name. The marker shows the source.", Convert("Name", "Edit {0}. The marker shows the source."));
        Assert.Equal("Edit this value. The marker shows the source.", Convert(null, "Edit {0}. The marker shows the source."));
        Assert.IsType<string>(Convert(null, "Edit {0}. The marker shows the source."));
    }

    [Fact]
    public void ATipThatIsNotATextKeepsItsValue() => StaTestHelper.Run(() =>
    {
        var element = new TextBlock { Text = "x" };
        Assert.Same(element, Convert(element, "Default tip text for this control."));
    });

    [Fact]
    public void TheTipStyleHidesATipWithNoContent() => StaTestHelper.Run(() =>
    {
        Assert.True(TipIsEmptyConverter.IsEmpty(""));
        Assert.True(TipIsEmptyConverter.IsEmpty("  \t"));
        Assert.True(TipIsEmptyConverter.IsEmpty(new TextBlock()));
        Assert.True(TipIsEmptyConverter.IsEmpty(new TextBlock { Text = " " }));
        Assert.True(TipIsEmptyConverter.IsEmpty(new ContentControl()));
        Assert.False(TipIsEmptyConverter.IsEmpty("A tip."));
        Assert.False(TipIsEmptyConverter.IsEmpty(new TextBlock { Text = "A tip." }));
        Assert.False(TipIsEmptyConverter.IsEmpty(new StackPanel()));
    });

    [Fact]
    public void EveryControlShowsItsTipWhileItIsOff() => StaTestHelper.Run(() =>
    {
        // Register is idempotent and the setting is per process, so the order of the tests does not matter: the first call sets it, every later call does nothing.
        TipDefaults.Register();
        TipDefaults.Register();
        FrameworkElement[] controls =
        [
            new Button(), new Wpf.Ui.Controls.Button(), new System.Windows.Controls.Primitives.ToggleButton(), new CheckBox(), new System.Windows.Controls.RadioButton(), new ComboBox(), new TextBox(),
            new Wpf.Ui.Controls.TextBox(), new DatePicker(), new MenuItem(), new System.Windows.Controls.ListBox(), new TabItem(), new Expander(), new Wpf.Ui.Controls.ToggleSwitch(),
            new Wpf.Ui.Controls.SplitButton(), new Wpf.Ui.Controls.CardExpander()
        ];
        foreach (var control in controls)
            Assert.True(ToolTipService.GetShowOnDisabled(control), $"{control.GetType().Name} does not show its tip while it is off.");
        var off = new Button { ToolTip = "Why this button is off.", IsEnabled = false };
        Assert.True(ToolTipService.GetShowOnDisabled(off));
    });

    [Fact]
    public void AHyperlinkAndEveryOtherContentElementShowItsTipWhileItIsOff() => StaTestHelper.Run(() =>
    {
        TipDefaults.Register();
        // A Hyperlink is a FrameworkContentElement, not a FrameworkElement: the default for FrameworkElement does not reach it.
        Assert.True(ToolTipService.GetShowOnDisabled(new System.Windows.Documents.Hyperlink()));
        Assert.True(ToolTipService.GetShowOnDisabled(new System.Windows.Documents.Run("x")));
    });

    [Fact]
    public void TheAppRegistersTheTipDefaultsWhenItStarts()
    {
        // The tests above call Register themselves, so they stay green when the app stops calling it. This test reads the start code of the app.
        var start = File.ReadAllText(Path.Combine(TooltipScanner.UiRoot(), "App.xaml.cs"));
        Assert.True(RegistersBeforeTheHost(start), "App.OnStartup must call TipDefaults.Register(); as a statement of its own, at the level of the method body, before Host.CreateDefaultBuilder.");
    }

    /// <summary>
    /// True when OnStartup holds a line that is only the call TipDefaults.Register(); at the indentation of its first statement (so not inside an if or a block, not in a
    /// comment), before the first line that holds Host.CreateDefaultBuilder.
    /// </summary>
    internal static bool RegistersBeforeTheHost(string startCode)
    {
        var at = startCode.IndexOf("void OnStartup", StringComparison.Ordinal);
        if (at < 0) return false;
        var lines = startCode[at..].Replace("\r\n", "\n").Split('\n');
        var bodyStart = Array.FindIndex(lines, l => l.Trim() == "{");
        if (bodyStart < 0 || bodyStart + 1 >= lines.Length) return false;
        var indent = lines[bodyStart + 1].Length - lines[bodyStart + 1].TrimStart().Length;
        for (var i = bodyStart + 1; i < lines.Length; i++)
        {
            if (lines[i].Contains("Host.CreateDefaultBuilder", StringComparison.Ordinal)) return false;
            var level = lines[i].Length - lines[i].TrimStart().Length;
            if (level == indent && System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"^\s*(?:Helpers\.)?TipDefaults\.Register\(\);\s*$")) return true;
        }
        return false;
    }

    [Theory]
    [InlineData("        base.OnStartup(e);\n        Helpers.TipDefaults.Register();\n        var h = Host.CreateDefaultBuilder();\n", true)]
    [InlineData("        base.OnStartup(e);\n        // Helpers.TipDefaults.Register();\n        var h = Host.CreateDefaultBuilder();\n", false)]
    [InlineData("        base.OnStartup(e);\n        if (false)\n        {\n            TipDefaults.Register();\n        }\n        var h = Host.CreateDefaultBuilder();\n", false)]
    [InlineData("        base.OnStartup(e);\n        var h = Host.CreateDefaultBuilder();\n        TipDefaults.Register();\n", false)]
    [InlineData("        base.OnStartup(e);\n        var s = \"TipDefaults.Register();\";\n        var h = Host.CreateDefaultBuilder();\n", false)]
    public void TheStartCodeCheckNeedsTheCallAsAStatementBeforeTheHost(string body, bool expected) =>
        Assert.Equal(expected, RegistersBeforeTheHost("class A {\n    protected override async void OnStartup(StartupEventArgs e)\n    {\n" + body + "    }\n}"));

    [Fact]
    public void EveryTipTextBindingOfTheRealXamlHasAFallbackValue()
    {
        // The next test only shows what WPF does. This one reads the real XAML: a TipText binding with no FallbackValue is an offender of the scan.
        var (found, scanned) = TooltipScanner.ScanXaml();
        Assert.True(scanned > 700);
        Assert.DoesNotContain(found, o => o.Reason.Contains("FallbackValue", StringComparison.Ordinal));
    }

    [Fact]
    public void WpfUsesTheFallbackValueWhenABindingPathCannotResolveAndSkipsTheConverter() => StaTestHelper.Run(() =>
    {
        // This test documents WPF, not the app: EveryTipTextBindingOfTheRealXamlHasAFallbackValue is the test of the app.
        // The window has no profile yet: SelectedProfile is null, the path breaks, WPF uses FallbackValue and skips the converter.
        var model = new { SelectedProfile = (object?)null };
        var without = new Button { DataContext = model };
        without.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("SelectedProfile.Name") { Converter = TipTextConverter.Instance, ConverterParameter = "Profile: {0}|Chooses the profile." });
        Assert.NotEqual("Chooses the profile.", without.ToolTip);
        var with = new Button { DataContext = model };
        with.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("SelectedProfile.Name") { Converter = TipTextConverter.Instance, ConverterParameter = "Profile: {0}|Chooses the profile.", FallbackValue = "Chooses the profile." });
        Assert.Equal("Chooses the profile.", with.ToolTip);
    });
}
