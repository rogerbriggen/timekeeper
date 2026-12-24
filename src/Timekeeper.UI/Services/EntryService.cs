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

    public Task<TimeEntry> AddDurationAsync(DateOnly date, int minutes, string? note) =>
        StoreAsync(factory.NewDuration(date, minutes, note));

    /// <summary>The changing methods return null if the entry does not exist (anymore).</summary>
    public Task<TimeEntry?> EditTimestampAsync(Guid id, DateOnly date, TimeOnly at, string? note) =>
        ChangeAsync(id, e => e.IsDeleted ? null : factory.EditTimestamp(e, date, at, note));

    public Task<TimeEntry?> EditDurationAsync(Guid id, DateOnly date, int minutes, string? note) =>
        ChangeAsync(id, e => e.IsDeleted ? null : factory.EditDuration(e, date, minutes, note));

    public Task<TimeEntry?> DeleteAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? null : factory.Delete(e));

    public Task<TimeEntry?> RestoreAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? factory.Restore(e) : null);

    /// <summary>Makes an inactive timestamp count, with its time unchanged.</summary>
    public Task<TimeEntry?> ActivateAsync(Guid id) => SetInactiveAsync(id, false);

    /// <summary>Takes back an activation.</summary>
    public Task<TimeEntry?> DeactivateAsync(Guid id) => SetInactiveAsync(id, true);

    private Task<TimeEntry?> SetInactiveAsync(Guid id, bool inactive) => ChangeAsync(id, e =>
        e is { IsDeleted: false, Kind: EntryKind.Timestamp } && e.IsInactive != inactive ? factory.SetInactive(e, inactive) : null);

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
