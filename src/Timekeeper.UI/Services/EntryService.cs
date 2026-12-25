using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.UI.Services;

public sealed record PeriodData(PeriodSummary Summary, IReadOnlyList<TimeEntry> Entries);

/// <summary>All reading and changing of entries goes through this service.</summary>
public sealed class EntryService(
    IEntryStore store,
    EntryFactory factory,
    WorkCalculator calculator,
    SettingsService settings,
    SyncService sync,
    TimeProvider time)
{
    public event Action? Changed;

    public DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<PeriodData> LoadAsync(DateOnly from, DateOnly to)
    {
        var entries = await store.GetRangeAsync(from, to);
        var first = await store.GetFirstDateAsync();
        var work = (await settings.GetAsync()).Work;
        return new PeriodData(calculator.SummarizePeriod(from, to, entries, work, first), entries);
    }

    public Task<TimeEntry> StampNowAsync(string? note = null, bool inactive = false) =>
        StoreAsync(factory.NewTimestamp(note, inactive));

    public Task<TimeEntry> AddTimestampAsync(DateOnly date, TimeOnly at, string? note, bool inactive = false) =>
        StoreAsync(factory.NewTimestamp(date, at, note, inactive));

    /// <summary>The timestamp for a link, not stored yet.</summary>
    public TimeEntry Create(AddRequest request) => request is { Date: { } date, Time: { } at }
        ? factory.NewTimestamp(date, at, request.Note, request.Inactive)
        : factory.NewTimestamp(request.Note, request.Inactive);

    /// <summary>Stores a new entry from <see cref="Create"/>.</summary>
    public Task<TimeEntry> AddAsync(TimeEntry entry) => StoreAsync(entry);

    public Task<TimeEntry> AddDurationAsync(DateOnly date, int minutes, string? note) =>
        StoreAsync(factory.NewDuration(date, minutes, note));

    /// <summary>The changing methods return null if the entry does not exist (anymore).</summary>
    /// <param name="shown">
    /// The version which the user has edited. Sync can have stored a newer one since then, so only what differs from the
    /// shown version is changed.
    /// </param>
    public Task<TimeEntry?> EditTimestampAsync(TimeEntry shown, DateOnly date, TimeOnly at, string? note) =>
        ChangeAsync(shown.Id, e =>
        {
            if (e.IsDeleted)
            {
                return null;
            }

            // Date and time belong together. Taking one from each version would give a point in time which nobody has entered.
            var isMoved = date != shown.Date || !IsSameMinute(shown, at);
            var (newDate, newTime) = !isMoved && e.Timestamp is { } current
                ? (e.Date, TimeOnly.FromDateTime(current.DateTime))
                : (date, at);

            // Somebody who has seen an active timestamp and edits its note does not confirm one which was deactivated since then.
            return factory.EditTimestamp(e, newDate, newTime, MergeNote(shown, e, note), activate: isMoved || shown.IsInactive);
        });

    /// <param name="shown">See <see cref="EditTimestampAsync"/>.</param>
    public Task<TimeEntry?> EditDurationAsync(TimeEntry shown, DateOnly date, int minutes, string? note) =>
        ChangeAsync(shown.Id, e => e.IsDeleted ? null : factory.EditDuration(
            e,
            date == shown.Date ? e.Date : date,
            minutes == shown.DurationMinutes ? e.DurationMinutes ?? minutes : minutes,
            MergeNote(shown, e, note)));

    public Task<TimeEntry?> DeleteAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? null : factory.Delete(e));

    public Task<TimeEntry?> RestoreAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? factory.Restore(e) : null);

    /// <summary>Makes an inactive timestamp count, with its time unchanged.</summary>
    public Task<TimeEntry?> ActivateAsync(Guid id) => SetInactiveAsync(id, false);

    /// <summary>Takes back an activation.</summary>
    public Task<TimeEntry?> DeactivateAsync(Guid id) => SetInactiveAsync(id, true);

    private Task<TimeEntry?> SetInactiveAsync(Guid id, bool inactive) => ChangeAsync(id, e =>
        e is { IsDeleted: false, Kind: EntryKind.Timestamp } && e.IsInactive != inactive ? factory.SetInactive(e, inactive) : null);

    private static bool IsSameMinute(TimeEntry entry, TimeOnly at) =>
        entry.Timestamp is { } timestamp && timestamp.Hour == at.Hour && timestamp.Minute == at.Minute;

    // The factory trims the note, so a difference in white space is not a change.
    private static string? MergeNote(TimeEntry shown, TimeEntry current, string? note) =>
        (note?.Trim() ?? "") == (shown.Note?.Trim() ?? "") ? current.Note : note;

    // Sync can store a newer version between reading and writing. The change is then repeated on that version;
    // otherwise it could be older than what it replaces, and the backend would discard it.
    private async Task<TimeEntry?> ChangeAsync(Guid id, Func<TimeEntry, TimeEntry?> change)
    {
        while (await store.GetAsync(id) is { } existing && change(existing) is { } changed)
        {
            if (await store.TryReplaceLocalAsync(changed, existing.ModifiedAt))
            {
                return Stored(changed);
            }
        }

        return null;
    }

    private async Task<TimeEntry> StoreAsync(TimeEntry entry)
    {
        await store.PutLocalAsync(entry);
        return Stored(entry);
    }

    private TimeEntry Stored(TimeEntry entry)
    {
        sync.RequestSync();
        Changed?.Invoke();
        return entry;
    }
}
