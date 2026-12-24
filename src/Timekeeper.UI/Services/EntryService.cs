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

    public Task<TimeEntry> StampNowAsync(string? note = null) => StoreAsync(factory.NewTimestamp(note));

    public Task<TimeEntry> AddTimestampAsync(DateOnly date, TimeOnly at, string? note) =>
        StoreAsync(factory.NewTimestamp(date, at, note));

    public Task<TimeEntry> AddDurationAsync(DateOnly date, int minutes, string? note) =>
        StoreAsync(factory.NewDuration(date, minutes, note));

    /// <summary>The changing methods return null if the entry does not exist (anymore).</summary>
    public Task<TimeEntry?> EditTimestampAsync(Guid id, DateOnly date, TimeOnly at, string? note) =>
        ChangeAsync(id, e => e.IsDeleted ? null : factory.EditTimestamp(e, date, at, note));

    public Task<TimeEntry?> EditDurationAsync(Guid id, DateOnly date, int minutes, string? note) =>
        ChangeAsync(id, e => e.IsDeleted ? null : factory.EditDuration(e, date, minutes, note));

    public Task<TimeEntry?> DeleteAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? null : factory.Delete(e));

    public Task<TimeEntry?> RestoreAsync(Guid id) => ChangeAsync(id, e => e.IsDeleted ? factory.Restore(e) : null);

    // Reads the stored version, so that a change received by sync in the meantime keeps its ModifiedAt order.
    private async Task<TimeEntry?> ChangeAsync(Guid id, Func<TimeEntry, TimeEntry?> change)
    {
        var existing = await store.GetAsync(id);
        return existing is not null && change(existing) is { } changed ? await StoreAsync(changed) : null;
    }

    private async Task<TimeEntry> StoreAsync(TimeEntry entry)
    {
        await store.PutLocalAsync(entry);
        sync.RequestSync();
        Changed?.Invoke();
        return entry;
    }
}
