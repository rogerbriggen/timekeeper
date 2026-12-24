using Timekeeper.Core.Model;

namespace Timekeeper.Core.Calculation;

public sealed class WorkCalculator(TimeProvider time)
{
    /// <param name="firstDate">The earliest day with an entry, or null if nothing has been recorded yet.</param>
    public DaySummary SummarizeDay(DateOnly date, IEnumerable<TimeEntry> entries, WorkSettings settings, DateOnly? firstDate)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(settings);
        return Summarize(date, entries.Where(e => e.Date == date), settings, firstDate, time.GetUtcNow());
    }

    public PeriodSummary SummarizePeriod(DateOnly from, DateOnly to, IEnumerable<TimeEntry> entries, WorkSettings settings, DateOnly? firstDate)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);

        var byDate = entries.ToLookup(e => e.Date);
        var now = time.GetUtcNow();
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .Select(i => from.AddDays(i))
            .Select(date => Summarize(date, byDate[date], settings, firstDate, now))
            .ToList();

        return new PeriodSummary { From = from, To = to, Days = days };
    }

    private DaySummary Summarize(DateOnly date, IEnumerable<TimeEntry> entriesOfDay, WorkSettings settings, DateOnly? firstDate, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, time.LocalTimeZone).DateTime);
        var active = entriesOfDay.Where(e => !e.IsDeleted).ToList();
        var allTimestamps = active
            .Where(e => e is { Kind: EntryKind.Timestamp, Timestamp: not null })
            .OrderBy(e => e.Timestamp!.Value.UtcDateTime)
            .ThenBy(e => e.Id)
            .ToList();
        var timestamps = allTimestamps.Where(e => !e.IsInactive).ToList();
        var durations = active
            .Where(e => e is { Kind: EntryKind.Duration, DurationMinutes: not null })
            .OrderBy(e => e.Id)
            .ToList();

        var slices = new List<TimeSlice>();
        var state = DayState.Complete;
        foreach (var pair in timestamps.Chunk(2))
        {
            var start = pair[0];
            if (pair.Length == 2)
            {
                slices.Add(new TimeSlice(start, pair[1], Minutes(start.Timestamp!.Value, pair[1].Timestamp!.Value)));
            }
            else if (date == today)
            {
                state = DayState.Running;
                slices.Add(new TimeSlice(start, null, Math.Max(0, Minutes(start.Timestamp!.Value, now))));
            }
            else
            {
                state = DayState.Incomplete;
                slices.Add(new TimeSlice(start, null, 0));
            }
        }

        List<TimeEntry> ordered = [.. timestamps, .. durations];
        return new DaySummary
        {
            Date = date,
            Entries = ordered,
            Inactive = [.. allTimestamps.Where(e => e.IsInactive)],
            Slices = slices,
            WorkedMinutes = slices.Sum(s => s.Minutes) + durations.Sum(d => d.DurationMinutes!.Value),
            TargetMinutes = settings.TargetMinutes(date),
            IsDue = ordered.Count > 0 || (date >= firstDate && date <= today),
            State = state,
        };
    }

    private static int Minutes(DateTimeOffset start, DateTimeOffset end) => (int)(end - start).TotalMinutes;
}
