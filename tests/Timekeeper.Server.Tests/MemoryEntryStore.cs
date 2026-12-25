using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.Server.Tests;

internal sealed class MemoryEntryStore : IEntryStore
{
    private readonly Dictionary<Guid, StoredEntry> _entries = [];
    private SyncState? _state;

    public IEnumerable<TimeEntry> Entries => _entries.Values.Select(s => s.Entry).OrderBy(e => e.Id);

    public bool HasDirty => _entries.Values.Any(s => s.IsDirty);

    public Task<IReadOnlyList<TimeEntry>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TimeEntry>>([.. Entries.Where(e => e.Date >= from && e.Date <= to)]);

    public Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_entries.GetValueOrDefault(id)?.Entry);

    public Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default) =>
        Task.FromResult(Entries.Where(e => e is { IsDeleted: false, IsInactive: false }).Min(e => (DateOnly?)e.Date));

    public Task PutLocalAsync(TimeEntry entry, CancellationToken ct = default)
    {
        _entries[entry.Id] = new StoredEntry(entry, true);
        return Task.CompletedTask;
    }

    public Task<bool> TryReplaceLocalAsync(TimeEntry entry, DateTimeOffset expectedModifiedAt, CancellationToken ct = default)
    {
        if (_entries.GetValueOrDefault(entry.Id)?.Entry.ModifiedAt != expectedModifiedAt)
        {
            return Task.FromResult(false);
        }

        _entries[entry.Id] = new StoredEntry(entry, true);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<TimeEntry>> GetDirtyAsync(int max, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TimeEntry>>(
            [.. _entries.Values.Where(s => s.IsDirty).Select(s => s.Entry).OrderBy(e => e.Id).Take(max)]);

    public Task<bool> ApplySyncAsync(
        IReadOnlyList<TimeEntry> pushed, IReadOnlyList<TimeEntry> received, SyncState? expected, SyncState state, CancellationToken ct = default)
    {
        if (_state != expected)
        {
            return Task.FromResult(false);
        }

        foreach (var entry in pushed)
        {
            if (_entries.TryGetValue(entry.Id, out var stored) && stored.Entry.ModifiedAt == entry.ModifiedAt)
            {
                _entries[entry.Id] = stored with { IsDirty = false };
            }
        }

        foreach (var entry in received)
        {
            if (!_entries.TryGetValue(entry.Id, out var stored) || !stored.IsDirty || stored.Entry.ModifiedAt <= entry.ModifiedAt)
            {
                _entries[entry.Id] = new StoredEntry(entry, false);
            }
        }

        _state = state;
        return Task.FromResult(true);
    }

    public Task<SyncState?> GetSyncStateAsync(CancellationToken ct = default) => Task.FromResult(_state);

    public Task<bool> ResetSyncAsync(SyncState? expected, SyncState state, CancellationToken ct = default)
    {
        if (_state != expected)
        {
            return Task.FromResult(false);
        }

        foreach (var (id, stored) in _entries.ToList())
        {
            _entries[id] = stored with { IsDirty = true };
        }

        _state = state;
        return Task.FromResult(true);
    }
}
