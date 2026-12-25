using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Platform;

namespace Timekeeper.UI.Tests;

internal sealed class FakeStore : IEntryStore, ISettingsStore
{
    private readonly Dictionary<Guid, StoredEntry> _entries = [];
    private SyncState? _state;

    public AppSettings Settings { get; set; } = new();

    public SyncState? State => _state;

    public bool Fails { get; set; }

    /// <summary>Lets a test change the store between reading and writing an entry.</summary>
    public Action? BeforeReplace { get; set; }

    /// <summary>Lets a test change the settings like another tab, just before the dirty entries are read.</summary>
    public Action? BeforeDirtyRead { get; set; }

    /// <summary>Lets a test change the settings like another tab, after a change was calculated and before it is stored.</summary>
    public Action? BeforeSettingsSaved { get; set; }

    /// <summary>Makes loading and changing settings asynchronous, so that calls can overlap.</summary>
    public bool SlowSettings { get; set; }

    public IReadOnlyList<TimeEntry> All => [.. _entries.Values.Select(s => s.Entry)];

    public IReadOnlyList<TimeEntry> Active => [.. All.Where(e => !e.IsDeleted)];

    public Task<IReadOnlyList<TimeEntry>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TimeEntry>>([.. All.Where(e => e.Date >= from && e.Date <= to)]);

    public Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_entries.GetValueOrDefault(id)?.Entry);

    public Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default) =>
        Task.FromResult(Active.Where(e => !e.IsInactive).Min(e => (DateOnly?)e.Date));

    public Task PutLocalAsync(TimeEntry entry, CancellationToken ct = default)
    {
        _entries[entry.Id] = new StoredEntry(entry, true);
        return Task.CompletedTask;
    }

    public Task<bool> TryReplaceLocalAsync(TimeEntry entry, DateTimeOffset expectedModifiedAt, CancellationToken ct = default)
    {
        BeforeReplace?.Invoke();
        if (_entries.GetValueOrDefault(entry.Id)?.Entry.ModifiedAt != expectedModifiedAt)
        {
            return Task.FromResult(false);
        }

        _entries[entry.Id] = new StoredEntry(entry, true);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<TimeEntry>> GetDirtyAsync(int max, CancellationToken ct = default)
    {
        BeforeDirtyRead?.Invoke();
        return Fails
            ? throw new InvalidOperationException("The storage is broken.")
            : Task.FromResult<IReadOnlyList<TimeEntry>>([.. _entries.Values.Where(s => s.IsDirty).Select(s => s.Entry).Take(max)]);
    }

    public Task<bool> ApplySyncAsync(
        IReadOnlyList<TimeEntry> pushed, IReadOnlyList<TimeEntry> received, SyncState? expected, SyncState state, CancellationToken ct = default)
    {
        if (_state != expected)
        {
            return Task.FromResult(false);
        }

        foreach (var entry in pushed.Concat(received))
        {
            _entries[entry.Id] = new StoredEntry(entry, false);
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

        _state = state;
        return Task.FromResult(true);
    }

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        var settings = Settings;
        if (SlowSettings)
        {
            await Task.Delay(20, ct);
        }

        return settings;
    }

    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken ct = default)
    {
        while (true)
        {
            var stored = await LoadAsync(ct);
            var updated = change(stored);
            BeforeSettingsSaved?.Invoke();
            if (ReferenceEquals(Settings, stored))
            {
                return Settings = updated;
            }
        }
    }
}

internal sealed class FakePlatform : IPlatform
{
    public string AppUrl => "https://time.example/";

    public event Action? Resumed;

    public event Action? UpdateAvailable;

    public bool IsUpdateAvailable { get; private set; }

    public List<string> SavedFiles { get; } = [];

    /// <summary>What happens instead of saving a file; false means that the user cancels.</summary>
    public Func<bool>? OnSaveFile { get; set; }

    public void Resume() => Resumed?.Invoke();

    public void OfferUpdate()
    {
        IsUpdateAvailable = true;
        UpdateAvailable?.Invoke();
    }

    public Task ApplyUpdateAsync() => Task.CompletedTask;

    public Task<bool> SaveFileAsync(string fileName, string contentType, byte[] content)
    {
        if (OnSaveFile is { } save)
        {
            return Task.FromResult(save());
        }

        SavedFiles.Add(fileName);
        return Task.FromResult(true);
    }

    public Task CopyTextAsync(string text) => Task.CompletedTask;

    public Task ReloadAsync() => Task.CompletedTask;

    public Task ShowModalAsync(ElementReference dialog) => Task.CompletedTask;

    public Task CloseModalAsync(ElementReference dialog) => Task.CompletedTask;
}

/// <summary>Several services can share it, like the tabs of a browser.</summary>
internal sealed class FakeSyncLock : ISyncLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly TaskCompletionSource _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsHeld => _gate.CurrentCount == 0;

    /// <summary>Completes when somebody has to wait for the lock.</summary>
    public Task Blocked => _blocked.Task.WaitAsync(TimeSpan.FromSeconds(10));

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct = default)
    {
        // In one step, because two callers which first look and then wait could both find it free.
        if (!await _gate.WaitAsync(TimeSpan.Zero, ct))
        {
            _blocked.TrySetResult();
            await _gate.WaitAsync(ct);
        }

        return new Held(_gate);
    }

    private sealed class Held(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeBackend : HttpMessageHandler
{
    private readonly Guid _dataset = Guid.NewGuid();

    /// <summary>Number of sync requests.</summary>
    public int Requests { get; private set; }

    public bool LastRequestHadKey { get; private set; }

    public bool Unreachable { get; set; }

    public List<TimeEntry> Changes { get; } = [];

    public SessionInfo Session { get; set; } = new(false, false, null);

    public int SessionRequests { get; private set; }

    /// <summary>The answer about the session waits for this task.</summary>
    public Task SessionDelay { get; set; } = Task.CompletedTask;

    /// <summary>The sign-out waits for this task.</summary>
    public Task SignOutDelay { get; set; } = Task.CompletedTask;

    /// <summary>Rejects the sync if nobody is signed in, like a backend without an API key.</summary>
    public bool RequiresSession { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unreachable)
        {
            Requests++;
            throw new HttpRequestException("unreachable");
        }

        switch (request.RequestUri!.AbsolutePath)
        {
            case ApiRoutes.Session:
                SessionRequests++;
                await SessionDelay;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(Session, CoreJsonContext.Default.SessionInfo),
                };
            case ApiRoutes.SignOut:
                await SignOutDelay;
                Session = Session with { IsSignedIn = false, Name = null };
                return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        Requests++;
        LastRequestHadKey = request.Headers.Contains(ApiRoutes.ApiKeyHeader);
        if (RequiresSession && !Session.IsSignedIn)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var response = new SyncResponse(_dataset, false, Changes.Count, false, [.. Changes]);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(response, CoreJsonContext.Default.SyncResponse),
        };
    }
}
