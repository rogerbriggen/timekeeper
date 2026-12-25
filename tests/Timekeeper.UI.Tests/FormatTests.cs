using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public class FormatTests
{
    [Theory]
    [InlineData("1899-12-31", false)]
    [InlineData("1900-01-01", true)]
    [InlineData("2200-12-31", true)]
    [InlineData("2201-01-01", false)]
    public void Dates_outside_the_shared_limits_cannot_be_entered(string text, bool expected) =>
        Assert.Equal(expected, Format.TryParseDate(text, out _));
}
