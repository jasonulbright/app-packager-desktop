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
}


