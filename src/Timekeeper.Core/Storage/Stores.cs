using Timekeeper.Core.Model;

namespace Timekeeper.Core.Storage;

/// <summary>An entry as stored on the device. Dirty means: not yet accepted by the backend.</summary>
public sealed record StoredEntry(TimeEntry Entry, bool IsDirty);

/// <summary>
/// Local storage of entries. Implemented per host (IndexedDB in the browser, for example SQLite in a MAUI app).
/// Every method is atomic.
/// </summary>
public interface IEntryStore
{
    /// <summary>Entries of the days from..to (inclusive), including tombstones.</summary>
    Task<IReadOnlyList<TimeEntry>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>The earliest day with an entry which counts (neither deleted nor inactive), or null.</summary>
    Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default);

    /// <summary>Stores a local change and marks it dirty.</summary>
    Task PutLocalAsync(TimeEntry entry, CancellationToken ct = default);

    /// <summary>
    /// Stores a local change of an existing entry and marks it dirty, but only if the stored version still has
    /// the given <see cref="TimeEntry.ModifiedAt"/>. Returns false, and changes nothing, if it does not.
    /// </summary>
    Task<bool> TryReplaceLocalAsync(TimeEntry entry, DateTimeOffset expectedModifiedAt, CancellationToken ct = default);

    Task<IReadOnlyList<TimeEntry>> GetDirtyAsync(int max, CancellationToken ct = default);

    /// <summary>
    /// Applies the result of one sync request in a single transaction:
    /// clears the dirty flag of each pushed entry that has not been modified since it was read,
    /// stores each received entry (not dirty) unless the local one is dirty and newer, then stores the state.
    /// Returns false, and changes nothing, if the stored state is not <paramref name="expected"/> any more: another tab has synced
    /// since the request was built, and the older response could replace newer entries and move the cursor back.
    /// </summary>
    Task<bool> ApplySyncAsync(
        IReadOnlyList<TimeEntry> pushed, IReadOnlyList<TimeEntry> received, SyncState? expected, SyncState state, CancellationToken ct = default);

    Task<SyncState?> GetSyncStateAsync(CancellationToken ct = default);

    /// <summary>
    /// Marks all entries dirty and stores the new state; used when the backend data set changed.
    /// Returns false, and changes nothing, if the stored state is not <paramref name="expected"/> any more.
    /// </summary>
    Task<bool> ResetSyncAsync(SyncState? expected, SyncState state, CancellationToken ct = default);
}

/// <param name="DatasetId">Identifies the data set of the user in the backend.</param>
/// <param name="Cursor">Highest revision received so far.</param>
public sealed record SyncState(Guid DatasetId, long Cursor);

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken ct = default);

    /// <summary>
    /// Changes the stored settings and returns the new ones. Nothing which another tab saves at the same time is lost: the change
    /// is then repeated on the newer settings. <paramref name="change"/> can therefore run several times, and only its last run counts.
    /// </summary>
    Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken ct = default);
}
