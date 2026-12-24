using Timekeeper.Core.Model;

namespace Timekeeper.Server.Data;

public sealed class UserRow
{
    public required string UserId { get; init; }

    public required Guid DatasetId { get; init; }

    public long LastRevision { get; set; }
}

/// <summary>
/// Times are stored as ticks, so that they survive the round trip exactly: clients compare
/// <see cref="TimeEntry.ModifiedAt"/> for equality.
/// </summary>
public sealed class EntryRow
{
    public required string UserId { get; init; }

    public required Guid Id { get; init; }

    public EntryKind Kind { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Ticks of the local time; the offset is in <see cref="TimestampOffsetMinutes"/>.</summary>
    public long? TimestampTicks { get; set; }

    public int? TimestampOffsetMinutes { get; set; }

    public int? DurationMinutes { get; set; }

    public string? Note { get; set; }

    /// <summary>UTC ticks.</summary>
    public long ModifiedAtTicks { get; set; }

    public bool IsDeleted { get; set; }

    public bool IsInactive { get; set; }

    public long Revision { get; set; }

    public void Apply(TimeEntry entry, long revision)
    {
        Kind = entry.Kind;
        Date = entry.Date;
        TimestampTicks = entry.Timestamp?.Ticks;
        TimestampOffsetMinutes = entry.Timestamp is { } t ? (int)t.Offset.TotalMinutes : null;
        DurationMinutes = entry.DurationMinutes;
        Note = entry.Note;
        ModifiedAtTicks = entry.ModifiedAt.UtcTicks;
        IsDeleted = entry.IsDeleted;
        IsInactive = entry.IsInactive;
        Revision = revision;
    }

    public TimeEntry ToEntry() => new()
    {
        Id = Id,
        Kind = Kind,
        Date = Date,
        Timestamp = TimestampTicks is { } ticks
            ? new DateTimeOffset(ticks, TimeSpan.FromMinutes(TimestampOffsetMinutes!.Value))
            : null,
        DurationMinutes = DurationMinutes,
        Note = Note,
        ModifiedAt = new DateTimeOffset(ModifiedAtTicks, TimeSpan.Zero),
        IsDeleted = IsDeleted,
        IsInactive = IsInactive,
    };
}
