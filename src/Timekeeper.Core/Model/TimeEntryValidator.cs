namespace Timekeeper.Core.Model;

public static class TimeEntryValidator
{
    // A value near the end of the calendar would win every conflict and overflow with the next edit.
    private const int MaxYear = 2200;

    /// <summary>Consistency check for entries from an untrusted source.</summary>
    public static bool IsValid(TimeEntry e)
    {
        if (e is null || e.Id == Guid.Empty || e.ModifiedAt.Offset != TimeSpan.Zero || e.ModifiedAt.Year > MaxYear || e.Note?.Length > TimeEntry.MaxNoteLength)
        {
            return false;
        }

        return e.Kind switch
        {
            EntryKind.Timestamp => e.DurationMinutes is null
                && e.Timestamp is { } timestamp
                && timestamp.Ticks % TimeSpan.TicksPerMinute == 0
                && DateOnly.FromDateTime(timestamp.DateTime) == e.Date,
            EntryKind.Duration => e.Timestamp is null
                && !e.IsInactive
                && e.DurationMinutes is { } minutes
                && minutes != 0
                && minutes >= -TimeEntry.MaxAbsoluteMinutes
                && minutes <= TimeEntry.MaxAbsoluteMinutes,
            _ => false,
        };
    }
}
