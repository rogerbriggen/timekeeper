namespace Timekeeper.Core.Model;

public sealed record WorkSettings
{
    /// <summary>Length of a workday in minutes.</summary>
    public int WorkdayMinutes { get; init; } = 8 * 60;

    public IReadOnlyList<DayOfWeek> Workdays { get; init; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public int TargetMinutes(DateOnly date) => Workdays.Contains(date.DayOfWeek) ? WorkdayMinutes : 0;
}
