namespace Timekeeper.Core.Model;

public static class TimeEntryValidator
{
    /// <summary>
    /// Consistency check for entries from an untrusted source. It does not check <see cref="DateLimits"/>: entries outside
    /// were accepted once, and a single one must not make a device reject every response, or the server every request.
    /// </summary>
    public static bool IsValid(TimeEntry e)
    {
        // A change near the end of the calendar would win every conflict and overflow with the next edit.
        if (e is null || e.Id == Guid.Empty || e.ModifiedAt.Offset != TimeSpan.Zero || e.ModifiedAt.Year > DateLimits.MaxYear || e.Note?.Length > TimeEntry.MaxNoteLength)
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
