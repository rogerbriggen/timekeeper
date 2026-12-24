namespace Timekeeper.Core.Calculation;

public static class Periods
{
    /// <summary>Monday to Sunday.</summary>
    public static (DateOnly From, DateOnly To) Week(DateOnly date)
    {
        var from = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        var to = DateOnly.FromDayNumber(Math.Min(from.DayNumber + 6, DateOnly.MaxValue.DayNumber));
        return (from, to);
    }

    public static (DateOnly From, DateOnly To) Month(DateOnly date) =>
        (new DateOnly(date.Year, date.Month, 1), new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month)));
}
