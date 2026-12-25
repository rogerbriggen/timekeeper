using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Data;
using static Timekeeper.Server.Tests.TestData;

namespace Timekeeper.Server.Tests;

/// <summary>The rules do not depend on the database, so SQLite is enough.</summary>
public sealed class DateLimitTests : IDisposable
{
    private readonly TempDatabase _database = new();
    private readonly TestServer _server;
    private readonly HttpClient _client;

    public DateLimitTests()
    {
        _server = new TestServer(_database);
        _client = _server.CreateApiClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _database.Dispose();
    }

    private static TimeEntry On(int year, Guid? id = null, DateTimeOffset? modified = null, bool deleted = false) =>
        Entry(id, modified, deleted: deleted) with
        {
            Date = new DateOnly(year, 12, 24),
            Timestamp = new DateTimeOffset(year, 12, 24, 8, 15, 0, TimeSpan.FromHours(1)),
        };

    /// <summary>Stores an entry like a server without the limits did.</summary>
    private async Task StoreDirectlyAsync(TimeEntry entry)
    {
        await using var scope = _server.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<UserDataWriter>().ExecuteAsync("default", (db, user) =>
        {
            var row = new EntryRow { UserId = user.UserId, Id = entry.Id };
            row.Apply(entry, ++user.LastRevision);
            db.Entries.Add(row);
            return Task.FromResult(true);
        }, CancellationToken.None);
    }

    private async Task<SyncStatus> SyncAsync(MemoryEntryStore store) =>
        (await new SyncClient(_server.CreateClient(), store, new ApiKeyAuthenticator())
            .SyncAsync(new SyncSettings { Enabled = true, ApiKey = TestServer.Key })).Status;

    [Theory]
    [InlineData("0026-12-24T08:15:00+01:00", HttpStatusCode.BadRequest)]
    [InlineData("1899-12-31T23:59:00+01:00", HttpStatusCode.BadRequest)]
    [InlineData("1900-01-01T00:00:00+01:00", HttpStatusCode.Created)]
    [InlineData("2200-12-31T23:59:00-01:00", HttpStatusCode.Created)]
    [InlineData("2201-01-01T00:00:00+01:00", HttpStatusCode.BadRequest)]
    public async Task A_stamp_needs_a_local_day_within_the_limits(string time, HttpStatusCode expected)
    {
        using var body = new StringContent($$"""{"time":"{{time}}"}""", Encoding.UTF8, "application/json");

        using var response = await _client.PostAsync(ApiRoutes.Stamps, body);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created ? 1 : 0, (await _client.SyncAsync(null, 0)).Changes.Count);
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(2201)]
    public async Task A_new_entry_outside_the_limits_is_ignored_without_stopping_the_others(int year)
    {
        var valid = Entry();

        var response = await _client.SyncAsync(null, 0, On(year), valid);

        Assert.Equal(valid, Assert.Single(response.Changes));
        Assert.Equal(1, response.Cursor);
        Assert.Equal(valid, Assert.Single((await _client.SyncAsync(null, 0)).Changes));
    }

    [Fact]
    public async Task A_change_which_leaves_the_limits_loses_against_the_server_version()
    {
        var entry = Entry();
        var first = await _client.SyncAsync(null, 0, entry);

        var second = await _client.SyncAsync(first.DatasetId, first.Cursor, On(26, entry.Id, Modified.AddHours(1)));

        Assert.Equal(entry, Assert.Single(second.Changes));
        Assert.Equal(first.Cursor, second.Cursor);
    }

    [Fact]
    public async Task An_old_entry_outside_the_limits_can_be_corrected_or_deleted()
    {
        var corrected = On(26);
        var deleted = On(26);
        await StoreDirectlyAsync(corrected);
        await StoreDirectlyAsync(deleted);
        TimeEntry[] changes =
        [
            On(2026, corrected.Id, Modified.AddHours(1)),
            On(26, deleted.Id, Modified.AddHours(1), deleted: true),
        ];

        await _client.SyncAsync(null, 0, changes);

        Assert.Equal(changes, (await _client.SyncAsync(null, 0)).Changes);
    }

    [Fact]
    public async Task A_device_still_syncs_with_a_server_which_has_an_old_entry_outside_the_limits()
    {
        var old = On(26);
        await StoreDirectlyAsync(old);
        var store = new MemoryEntryStore();
        var own = Entry();
        await store.PutLocalAsync(own);

        Assert.Equal(SyncStatus.Success, await SyncAsync(store));

        Assert.Equal(2, store.Entries.Count());
        Assert.Contains(old, store.Entries);
        Assert.Contains(own, (await _client.SyncAsync(null, 0)).Changes);
    }

    [Fact]
    public async Task A_device_with_an_old_entry_outside_the_limits_can_fill_a_new_server()
    {
        var old = On(26);
        var own = Entry();
        var store = new MemoryEntryStore();

        // The device was synced with another server and has to upload everything after the reset.
        await store.ApplySyncAsync([], [old, own], null, new SyncState(Guid.NewGuid(), 42));

        Assert.Equal(SyncStatus.Success, await SyncAsync(store));

        // The entry stays on the device and is not sent again.
        Assert.False(store.HasDirty);
        Assert.Contains(old, store.Entries);
        Assert.Equal(own, Assert.Single((await _client.SyncAsync(null, 0)).Changes));
    }
}
