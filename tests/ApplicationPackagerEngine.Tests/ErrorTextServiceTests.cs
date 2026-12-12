using System.ComponentModel;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>The text of an error code, with the console library replaced so that no test needs a console.</summary>
public sealed class ErrorTextServiceTests
{
    private static readonly ErrorTextService NoConsole = new(_ => null);

    [Theory]
    [InlineData(-2016410844L)]
    [InlineData(0x87D00324L)]
    public void TheLibraryGetsTheSignedDecimalFormAndItsTextIsTrimmed(long code)
    {
        var asked = new List<string>();
        var service = new ErrorTextService(number =>
        {
            asked.Add(number);
            return " The application was not detected. \r\n";
        });

        Assert.Equal("The application was not detected.", service.Text(code));
        Assert.Equal(["-2016410844"], asked);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(0x100000000L)]
    [InlineData(-2147483649L)]
    public void ZeroAndAValueOutsideThirtyTwoBitsHaveNoText(long code) =>
        Assert.Equal("", new ErrorTextService(_ => "text").Text(code));

    [Theory]
    [InlineData(5L, 5)]
    [InlineData(1603L, 1603)]
    [InlineData(0x80070005L, 5)]
    [InlineData(-2147024891L, 5)]
    public void WithoutAConsoleAWindowsCodeAndItsHResultGiveTheWindowsText(long code, int win32) =>
        Assert.Equal(new Win32Exception(win32).Message.Trim(), NoConsole.Text(code));

    [Theory]
    [InlineData(0x87D00324L)]
    [InlineData(0x80004005L)]
    [InlineData(65536L)]
    [InlineData(65000L)]
    public void WithoutAConsoleAnotherCodeHasNoText(long code) => Assert.Equal("", NoConsole.Text(code));

    [Theory]
    [InlineData("Unknown Error (-2016410844)")]
    [InlineData("Script execution failed with error code -2016410844")]
    [InlineData("")]
    public void TheTextsOfAnUnknownCodeCountAsNoText(string libraryText)
    {
        var service = new ErrorTextService(_ => libraryText);

        Assert.Equal("", service.Text(0x87D00324));
        Assert.Equal(new Win32Exception(5).Message.Trim(), service.Text(5));
    }

    [Fact]
    public void ALibraryThatFailsLeavesTheWindowsText()
    {
        var service = new ErrorTextService(_ => throw new InvalidOperationException("broken"));

        Assert.Equal(new Win32Exception(5).Message.Trim(), service.Text(5));
        Assert.Equal("", service.Text(0x87D00324));
    }
}
