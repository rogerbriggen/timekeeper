using Timekeeper.Core.Model;

namespace Timekeeper.Core.Calculation;

/// <summary>A pair of timestamps. <see cref="End"/> is null if the last timestamp of the day has no partner.</summary>
public sealed record TimeSlice(TimeEntry Start, TimeEntry? End, int Minutes);

public enum DayState
{
    /// <summary>All timestamps are paired (or there are none).</summary>
    Complete,

    /// <summary>Today, with an open timestamp that counts until now.</summary>
    Running,

    /// <summary>Not today, with an open timestamp that counts as zero.</summary>
    Incomplete,
}

public sealed record DaySummary
{
    public required DateOnly Date { get; init; }

    /// <summary>Entries which count: active timestamps in chronological order, then durations.</summary>
    public required IReadOnlyList<TimeEntry> Entries { get; init; }

    /// <summary>Inactive timestamps in chronological order. They have no influence on any other property.</summary>
    public required IReadOnlyList<TimeEntry> Inactive { get; init; }

    public required IReadOnlyList<TimeSlice> Slices { get; init; }

    public required int WorkedMinutes { get; init; }

    /// <summary>Target according to the settings, whether or not it is due.</summary>
    public required int TargetMinutes { get; init; }

    /// <summary>
    /// False for days in the future without entries and for days before the first entry ever recorded.
    /// Such days do not count towards the target of a period.
    /// </summary>
    public required bool IsDue { get; init; }

    public required DayState State { get; init; }

    /// <summary>Worked minus target, or null if the day is not due.</summary>
    public int? DifferenceMinutes => IsDue ? WorkedMinutes - TargetMinutes : null;
}

public sealed record PeriodSummary
{
    public required DateOnly From { get; init; }

    /// <summary>Inclusive.</summary>
    public required DateOnly To { get; init; }

    /// <summary>One item for every day of the period, without gaps.</summary>
    public required IReadOnlyList<DaySummary> Days { get; init; }

    public int WorkedMinutes => Days.Sum(d => d.WorkedMinutes);

    /// <summary>Target of the days that are due.</summary>
    public int DueTargetMinutes => Days.Where(d => d.IsDue).Sum(d => d.TargetMinutes);

    /// <summary>Target of all days.</summary>
    public int FullTargetMinutes => Days.Sum(d => d.TargetMinutes);

    public int DifferenceMinutes => Days.Sum(d => d.DifferenceMinutes ?? 0);
}
