using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class NickTests
{
    [Theory]
    [InlineData("Ala", "Ala")]
    [InlineData("  Żółw \t 2 ", "Żółw 2")]
    [InlineData("J.-P. van_7", "J.-P. van_7")]
    [InlineData("Zo\u0301łw", "Zółw")] // o and a separate accent
    [InlineData("Nguyễn", "Nguyễn")]
    [InlineData("1234567890123456", "1234567890123456")]
    public void TakesPlainText(string typed, string nick) => Assert.Equal(nick, Nick.Clean(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("12345678901234567")]
    [InlineData("<b>Ala</b>")]
    [InlineData("Ala&amp;")]
    [InlineData("\"Ala\"")]
    [InlineData("Ala\u0000")]
    [InlineData("A\u200Bla")] // zero-width space
    [InlineData("\u202EalA")] // turns the text around
    [InlineData("\u3164")] // an invisible letter
    [InlineData("Ala😀")]
    public void RefusesTheRest(string? typed) => Assert.Null(Nick.Clean(typed));

    [Fact]
    public void RefusesBrokenUnicodeAndVeryLongText()
    {
        Assert.Null(Nick.Clean("Ala\uD83D")); // not InlineData: the test runner cannot pass it on
        Assert.Null(Nick.Clean(new string('a', 1_000_000)));
        Assert.Null(Nick.Clean("Ala" + new string(' ', 1_000_000)));
    }
}
