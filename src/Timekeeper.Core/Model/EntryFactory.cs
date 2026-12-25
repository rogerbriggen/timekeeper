namespace Timekeeper.Core.Model;

/// <summary>The only place where entries are created or changed.</summary>
public sealed class EntryFactory(TimeProvider time)
{
    private readonly TimeProvider _clock = time;

    public TimeEntry NewTimestamp(string? note = null, bool inactive = false) => NewTimestamp(_clock.GetUtcNow(), note, inactive);

    /// <summary>For a known instant. Unlike a local time, it is unique also when the clocks go back.</summary>
    public TimeEntry NewTimestamp(DateTimeOffset instant, string? note = null, bool inactive = false)
    {
        var local = TimeZoneInfo.ConvertTime(instant, _clock.LocalTimeZone);
        var timestamp = local.AddTicks(-(local.Ticks % TimeSpan.TicksPerMinute));
        return Timestamp(DateOnly.FromDateTime(timestamp.DateTime), timestamp, note, inactive);
    }

    public TimeEntry NewTimestamp(DateOnly date, TimeOnly time, string? note = null, bool inactive = false) =>
        Timestamp(date, ToLocal(date, time), note, inactive);

    public TimeEntry NewDuration(DateOnly date, int minutes, string? note = null) => new()
    {
        Id = Guid.CreateVersion7(),
        Kind = EntryKind.Duration,
        Date = date,
        DurationMinutes = CheckMinutes(minutes),
        Note = NormalizeNote(note),
        ModifiedAt = Now(),
    };

    /// <summary>Setting the time by hand confirms the timestamp, so an inactive one becomes active.</summary>
    /// <param name="activate">False if the time was not confirmed. The timestamp then stays as active or inactive as it is.</param>
    public TimeEntry EditTimestamp(TimeEntry existing, DateOnly date, TimeOnly time, string? note, bool activate = true)
    {
        RequireKind(existing, EntryKind.Timestamp);

        // Keeping the original value preserves the offset of a time which occurs twice when the clocks go back.
        var unchanged = existing.Timestamp is { } old
            && existing.Date == date
            && old.Hour == time.Hour
            && old.Minute == time.Minute;

        return existing with
        {
            Date = date,
            Timestamp = unchanged ? existing.Timestamp : ToLocal(date, time),
            Note = NormalizeNote(note),
            IsInactive = existing.IsInactive && !activate,
            ModifiedAt = NextModifiedAt(existing),
        };
    }

    public TimeEntry EditDuration(TimeEntry existing, DateOnly date, int minutes, string? note)
    {
        RequireKind(existing, EntryKind.Duration);

        return existing with
        {
            Date = date,
            DurationMinutes = CheckMinutes(minutes),
            Note = NormalizeNote(note),
            ModifiedAt = NextModifiedAt(existing),
        };
    }

    public TimeEntry SetInactive(TimeEntry existing, bool inactive)
    {
        RequireKind(existing, EntryKind.Timestamp);
        return existing with { IsInactive = inactive, ModifiedAt = NextModifiedAt(existing) };
    }

    public TimeEntry Delete(TimeEntry existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        return existing with { IsDeleted = true, ModifiedAt = NextModifiedAt(existing) };
    }

    public TimeEntry Restore(TimeEntry existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        return existing with { IsDeleted = false, ModifiedAt = NextModifiedAt(existing) };
    }

    private TimeEntry Timestamp(DateOnly date, DateTimeOffset timestamp, string? note, bool inactive) => new()
    {
        Id = Guid.CreateVersion7(),
        Kind = EntryKind.Timestamp,
        Date = date,
        Timestamp = timestamp,
        Note = NormalizeNote(note),
        IsInactive = inactive,
        ModifiedAt = Now(),
    };

    private DateTimeOffset ToLocal(DateOnly date, TimeOnly time)
    {
        var zone = _clock.LocalTimeZone;
        var local = date.ToDateTime(new TimeOnly(time.Hour, time.Minute));
        if (!zone.IsInvalidTime(local))
        {
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }

        var before = zone.GetUtcOffset(local.AddDays(-1));
        var shifted = local + (zone.GetUtcOffset(local.AddDays(1)) - before);

        // A gap which ends at midnight would move the entry to the next day; keep the old offset then.
        return DateOnly.FromDateTime(shifted) == date
            ? new DateTimeOffset(shifted, zone.GetUtcOffset(shifted))
            : new DateTimeOffset(local, before);
    }

    private DateTimeOffset Now()
    {
        var now = _clock.GetUtcNow().ToUniversalTime();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }

    private DateTimeOffset NextModifiedAt(TimeEntry existing)
    {
        var previous = existing.ModifiedAt.ToUniversalTime();
        var minimum = previous.AddTicks(TimeSpan.TicksPerMillisecond - (previous.Ticks % TimeSpan.TicksPerMillisecond));
        var now = Now();
        return now > minimum ? now : minimum;
    }

    private static void RequireKind(TimeEntry existing, EntryKind kind)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (existing.Kind != kind)
        {
            throw new ArgumentException($"The entry is not of kind {kind}.", nameof(existing));
        }
    }

    private static int CheckMinutes(int minutes)
    {
        if (minutes == 0 || minutes < -TimeEntry.MaxAbsoluteMinutes || minutes > TimeEntry.MaxAbsoluteMinutes)
        {
            throw new ArgumentOutOfRangeException(nameof(minutes), minutes, "The duration must not be zero or longer than a day.");
        }

        return minutes;
    }

    private static string? NormalizeNote(string? note)
    {
        var trimmed = note?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= TimeEntry.MaxNoteLength
            ? trimmed
            : throw new ArgumentException($"The note is longer than {TimeEntry.MaxNoteLength} characters.", nameof(note));
    }
}
