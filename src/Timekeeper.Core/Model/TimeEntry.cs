namespace Timekeeper.Core.Model;

public enum EntryKind
{
    /// <summary>A point in time. The timestamps of a day are paired in/out alternately.</summary>
    Timestamp = 0,

    /// <summary>A manually entered amount of time, positive or negative.</summary>
    Duration = 1,
}

/// <summary>
/// One recorded item. Immutable: an edit creates a copy with a newer <see cref="ModifiedAt"/>.
/// Deleted entries stay as tombstones so that the deletion can be synced.
/// </summary>
public sealed record TimeEntry
{
    public const int MaxNoteLength = 500;
    public const int MaxAbsoluteMinutes = 24 * 60;

    public required Guid Id { get; init; }

    public required EntryKind Kind { get; init; }

    /// <summary>The local calendar day the entry belongs to.</summary>
    public required DateOnly Date { get; init; }

    /// <summary>Local time with its UTC offset, whole minutes. Set only for <see cref="EntryKind.Timestamp"/>.</summary>
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>Signed amount in minutes. Set only for <see cref="EntryKind.Duration"/>.</summary>
    public int? DurationMinutes { get; init; }

    public string? Note { get; init; }

    /// <summary>UTC time of the last change, whole milliseconds. Decides sync conflicts (last write wins).</summary>
    public required DateTimeOffset ModifiedAt { get; init; }

    public bool IsDeleted { get; init; }

    /// <summary>
    /// A timestamp which is only a reminder, for example sent by an automation based on the location.
    /// It is shown, but does not count and does not take part in the in/out pairs until the user activates it.
    /// </summary>
    public bool IsInactive { get; init; }
}
