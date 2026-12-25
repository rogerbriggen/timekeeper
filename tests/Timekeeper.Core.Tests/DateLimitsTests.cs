using System.Globalization;
using Timekeeper.Core.Model;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class DateLimitsTests
{
    [Theory]
    [InlineData("0001-01-01", false)]
    [InlineData("1899-12-31", false)]
    [InlineData("1900-01-01", true)]
    [InlineData("2200-12-31", true)]
    [InlineData("2201-01-01", false)]
    [InlineData("9999-12-31", false)]
    public void Only_days_from_1900_to_2200_are_allowed(string date, bool expected) =>
        Assert.Equal(expected, DateLimits.Contains(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)));

    [Fact]
    public void An_old_entry_outside_the_limits_is_still_consistent()
    {
        // Otherwise one such entry on the server would make every device reject the whole response.
        Assert.True(TimeEntryValidator.IsValid(Amount(new DateOnly(26, 12, 24), 30)));
    }
}
