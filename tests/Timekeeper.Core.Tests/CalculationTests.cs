using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class CalculationTests
{
    private readonly WorkCalculator _calculator = new(Clock());
    private readonly WorkSettings _settings = new();

    [Fact]
    public void PairsTimestampsAndAddsDurations()
    {
        var date = Today.AddDays(-1);
        var deleted = At(date, 9) with { IsDeleted = true };
        TimeEntry[] entries =
        [
            Amount(date, -30), At(date, 17), At(date, 8), deleted, At(date, 13), At(date, 12),
            At(Today, 7),
        ];

        var day = _calculator.SummarizeDay(date, entries, _settings, date);

        Assert.Equal((4 * 60) + (4 * 60) - 30, day.WorkedMinutes);
        Assert.Equal(-30, day.DifferenceMinutes);
        Assert.Equal(DayState.Complete, day.State);
        Assert.Equal(2, day.Slices.Count);
        Assert.Equal(5, day.Entries.Count);
        Assert.Equal(EntryKind.Duration, day.Entries[^1].Kind);
        Assert.Equal([8, 12, 13, 17], day.Entries.Take(4).Select(e => e.Timestamp!.Value.Hour));
    }

    [Fact]
    public void InactiveTimestampsAreListedButDoNotCount()
    {
        TimeEntry Inactive(DateOnly date, int hour) => At(date, hour) with { IsInactive = true };
        var date = Today.AddDays(-1);

        var day = _calculator.SummarizeDay(date, [At(date, 8), Inactive(date, 11), At(date, 12), Inactive(date, 7)], _settings, date);

        Assert.Equal(4 * 60, day.WorkedMinutes);
        Assert.Equal(DayState.Complete, day.State);
        Assert.Equal(2, day.Entries.Count);
        Assert.Equal([7, 11], day.Inactive.Select(e => e.Timestamp!.Value.Hour));

        var future = _calculator.SummarizeDay(Today.AddDays(1), [Inactive(Today.AddDays(1), 8)], _settings, date);
        Assert.False(future.IsDue);
        Assert.Equal(0, _calculator.SummarizeDay(Today, [Inactive(Today, 8)], _settings, date).WorkedMinutes);
    }

    [Fact]
    public void EqualInstantsAreOrderedById()
    {
        var a = At(Today, 8);
        var b = At(Today, 8);
        Guid[] expected = [.. new[] { a.Id, b.Id }.Order()];

        Assert.Equal(expected, _calculator.SummarizeDay(Today, [a, b], _settings, Today).Entries.Select(e => e.Id));
        Assert.Equal(expected, _calculator.SummarizeDay(Today, [b, a], _settings, Today).Entries.Select(e => e.Id));
    }

    [Fact]
    public void OpenTimestampRunsUntilNowOnlyToday()
    {
        var running = _calculator.SummarizeDay(Today, [At(Today, 13)], _settings, Today);
        Assert.Equal(DayState.Running, running.State);
        Assert.Equal(90, running.WorkedMinutes);
        Assert.Null(running.Slices[0].End);

        Assert.Equal(0, _calculator.SummarizeDay(Today, [At(Today, 23)], _settings, Today).WorkedMinutes);

        var past = Today.AddDays(-1);
        var incomplete = _calculator.SummarizeDay(past, [At(past, 8)], _settings, past);
        Assert.Equal(DayState.Incomplete, incomplete.State);
        Assert.Equal(0, incomplete.WorkedMinutes);
    }

    [Theory]
    [InlineData(3, 29, 180)]
    [InlineData(10, 25, 300)]
    public void DaylightSavingCountsElapsedTime(int month, int day, int expected)
    {
        var date = new DateOnly(2026, month, day);

        var summary = _calculator.SummarizeDay(date, [At(date, 0), At(date, 4)], _settings, date);

        Assert.Equal(expected, summary.WorkedMinutes);
    }

    [Fact]
    public void OnlyDueDaysCountTowardsTheTarget()
    {
        // Monday 2026-12-21 to Sunday 27, first entry on Tuesday, today is Thursday.
        var (from, to) = Periods.Week(Today);
        var tuesday = from.AddDays(1);
        var saturday = from.AddDays(5);
        TimeEntry[] entries = [Amount(tuesday, 480), Amount(saturday, 60)];

        var week = _calculator.SummarizePeriod(from, to, entries, _settings, tuesday);

        Assert.Equal(7, week.Days.Count);
        Assert.Equal([false, true, true, true, false, true, false], week.Days.Select(d => d.IsDue));
        Assert.Equal(540, week.WorkedMinutes);
        Assert.Equal(3 * 480, week.DueTargetMinutes);
        Assert.Equal(5 * 480, week.FullTargetMinutes);
        Assert.Equal(540 - (3 * 480), week.DifferenceMinutes);
    }

    [Fact]
    public void WithoutFirstDateOnlyDaysWithEntriesAreDue()
    {
        var month = Periods.Month(Today);

        Assert.DoesNotContain(_calculator.SummarizePeriod(month.From, month.To, [], _settings, null).Days, d => d.IsDue);
        Assert.True(_calculator.SummarizeDay(Today, [Amount(Today, 5)], _settings, null).IsDue);
    }

    [Theory]
    [InlineData("2026-12-21", "2026-12-21", "2026-12-27")]
    [InlineData("2026-12-27", "2026-12-21", "2026-12-27")]
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")]
    [InlineData("9999-12-31", "9999-12-27", "9999-12-31")]
    public void WeekRunsFromMondayToSunday(string date, string from, string to) =>
        Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), Periods.Week(DateOnly.Parse(date)));

    [Fact]
    public void MonthCoversLeapFebruary() =>
        Assert.Equal((new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), Periods.Month(new DateOnly(2028, 2, 10)));

    [Theory]
    [InlineData(504, false, "8:24")]
    [InlineData(-30, false, "-0:30")]
    [InlineData(65, true, "+1:05")]
    [InlineData(0, true, "0:00")]
    [InlineData(6000, false, "100:00")]
    [InlineData(int.MinValue, false, "-35791394:08")]
    public void FormatsDurations(int minutes, bool showPlus, string expected) =>
        Assert.Equal(expected, DurationFormat.Format(minutes, showPlus));

    [Theory]
    [InlineData("1:30", 90)]
    [InlineData("-0:30", -30)]
    [InlineData("\u22120:30", -30)]
    [InlineData("+1:30", 90)]
    [InlineData("1.5", 90)]
    [InlineData("1,5", 90)]
    [InlineData("8", 480)]
    [InlineData(" 8h ", 480)]
    [InlineData("1h30", 90)]
    [InlineData("1h 30m", 90)]
    [InlineData("30m", 30)]
    [InlineData("-90M", -90)]
    public void ParsesDurations(string text, int expected)
    {
        Assert.True(DurationFormat.TryParse(text, out var minutes));
        Assert.Equal(expected, minutes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("abc")]
    [InlineData("1:60")]
    [InlineData("1:5")]
    [InlineData("--1")]
    [InlineData("1h 90m")]
    [InlineData("1.5.5")]
    [InlineData("999999999999")]
    [InlineData("9999999999999999999999999999")]
    [InlineData("99999999999999999999999999999999999999999")]
    [InlineData("999999999999999999999999999:00")]
    public void RejectsInvalidDurations(string? text)
    {
        Assert.False(DurationFormat.TryParse(text, out var minutes));
        Assert.Equal(0, minutes);
    }
}
