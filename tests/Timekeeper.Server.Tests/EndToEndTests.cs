using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

public sealed class EndToEndTests : IDisposable
{
    private readonly TempDatabase _first = new();
    private readonly TempDatabase _second = new();

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
    }

    private sealed class Device(TestServer server)
    {
        private readonly SyncSettings _settings = new() { Enabled = true, ApiKey = TestServer.Key };
        private SyncClient? _client;

        public MemoryEntryStore Store { get; } = new();

        public EntryFactory Factory { get; } = new(server.Clock);

        public void Connect(TestServer target) =>
            _client = new SyncClient(target.CreateClient(), Store, new ApiKeyAuthenticator());

        public async Task SyncAsync()
        {
            if (_client is null)
            {
                Connect(server);
            }

            var result = await _client!.SyncAsync(_settings);
            Assert.Equal(SyncStatus.Success, result.Status);
            Assert.False(Store.HasDirty);
        }
    }

    [Fact]
    public async Task TwoDevicesConverge()
    {
        await using var server = new TestServer(_first);
        var phone = new Device(server);
        var desktop = new Device(server);

        async Task ConvergeAsync()
        {
            await phone.SyncAsync();
            await desktop.SyncAsync();
            await phone.SyncAsync();
            Assert.Equal(phone.Store.Entries, desktop.Store.Entries);
        }

        // More than one page on one side.
        for (var i = 0; i < SyncLimits.PageSize + 100; i++)
        {
            await phone.Store.PutLocalAsync(phone.Factory.NewDuration(TestData.Day, 30));
        }

        var stamp = desktop.Factory.NewTimestamp("start");
        await desktop.Store.PutLocalAsync(stamp);
        await ConvergeAsync();
        Assert.Equal(SyncLimits.PageSize + 101, desktop.Store.Entries.Count());

        // Conflict: the later edit wins, also if it is pushed first.
        var older = phone.Factory.EditTimestamp(stamp, stamp.Date, new TimeOnly(7, 0), "phone");
        server.Clock.Now = server.Clock.Now.AddMinutes(1);
        var newer = desktop.Factory.EditTimestamp(stamp, stamp.Date, new TimeOnly(9, 0), "desktop");
        await phone.Store.PutLocalAsync(older);
        await desktop.Store.PutLocalAsync(newer);
        await desktop.SyncAsync();
        await ConvergeAsync();
        Assert.Equal(newer, await phone.Store.GetAsync(stamp.Id));

        // Deletion.
        await phone.Store.PutLocalAsync(phone.Factory.Delete(newer));
        await ConvergeAsync();
        Assert.True((await desktop.Store.GetAsync(stamp.Id))!.IsDeleted);

        // The server loses its database.
        await using var replacement = new TestServer(_second);
        phone.Connect(replacement);
        desktop.Connect(replacement);
        var offline = desktop.Factory.NewTimestamp("after reset");
        await desktop.Store.PutLocalAsync(offline);
        await ConvergeAsync();
        Assert.Equal(SyncLimits.PageSize + 102, phone.Store.Entries.Count());
        Assert.Equal(offline, await phone.Store.GetAsync(offline.Id));
    }

    [Fact]
    public async Task ARestoredBackupIsFilledUpAgain()
    {
        await using var server = new TestServer(_first);
        var device = new Device(server);
        await device.Store.PutLocalAsync(device.Factory.NewTimestamp("one"));
        await device.SyncAsync();

        // Same data set, but older: the backup is taken before the second entry.
        using var backup = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_second.Path};Pooling=False");
        Directory.CreateDirectory(Path.GetDirectoryName(_second.Path)!);
        using (var source = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_first.Path};Pooling=False"))
        {
            source.Open();
            backup.Open();
            source.BackupDatabase(backup);
            backup.Close();
        }

        await device.Store.PutLocalAsync(device.Factory.NewTimestamp("two"));
        await device.SyncAsync();

        await using var restored = new TestServer(_second);
        device.Connect(restored);
        await device.SyncAsync();

        var fresh = new Device(restored);
        await fresh.SyncAsync();
        Assert.Equal(device.Store.Entries, fresh.Store.Entries);
        Assert.Equal(2, fresh.Store.Entries.Count());
    }
}
