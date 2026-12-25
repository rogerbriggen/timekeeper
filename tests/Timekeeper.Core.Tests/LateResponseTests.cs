using System.Net;
using System.Text;
using System.Text.Json;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

/// <summary>Another tab syncs the same store while a request is on its way.</summary>
public sealed class LateResponseTests
{
    private static readonly Guid Dataset = Guid.CreateVersion7();
    private static readonly SyncSettings Settings = new() { Enabled = true, ServerUrl = "https://example.test", ApiKey = "test-key" };

    private readonly InMemoryEntryStore _store = new();
    private readonly List<SyncRequest> _requests = [];

    /// <param name="respond">Gets the request and its number, starting at 1.</param>
    private SyncClient Client(Func<SyncRequest, int, Task<SyncResponse>> respond) =>
        new(new HttpClient(new Handler(this, respond)), _store, new ApiKeyAuthenticator());

    private static SyncResponse Ok(long cursor, params TimeEntry[] changes) => new(Dataset, false, cursor, false, changes);

    private async Task OtherTabStores(long cursor, params TimeEntry[] received) =>
        Assert.True(await _store.ApplySyncAsync([], received, await _store.GetSyncStateAsync(), new SyncState(Dataset, cursor)));

    [Fact]
    public async Task A_late_response_neither_replaces_a_newer_entry_nor_moves_the_cursor_back()
    {
        var old = At(Today, 8);
        var newer = old with { Note = "newer", ModifiedAt = old.ModifiedAt.AddMinutes(1) };
        await OtherTabStores(5);
        var client = Client(async (_, _) =>
        {
            await OtherTabStores(7, newer);
            return Ok(6, old);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 0), result);
        Assert.Single(_requests);
        Assert.Equal(new StoredEntry(newer, false), Assert.Single(_store.All));
        Assert.Equal(new SyncState(Dataset, 7), await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task A_change_stays_dirty_until_its_response_is_accepted()
    {
        await _store.PutLocalAsync(At(Today, 8));
        var client = Client(async (_, number) =>
        {
            if (number == 1)
            {
                await OtherTabStores(3);
            }

            return Ok(4);
        });

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 0), await client.SyncAsync(Settings));
        Assert.True(Assert.Single(_store.All).IsDirty);

        Assert.Equal(new SyncResult(SyncStatus.Success, 1, 0), await client.SyncAsync(Settings));
        Assert.False(Assert.Single(_store.All).IsDirty);
    }

    [Fact]
    public async Task A_late_reset_does_not_repeat_that_of_the_other_tab()
    {
        await _store.ApplySyncAsync([], [At(Today, 8)], null, new SyncState(Guid.NewGuid(), 42));
        var client = Client(async (_, _) =>
        {
            await OtherTabStores(9);
            return new SyncResponse(Dataset, true, 0, false, []);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 0), result);
        Assert.False(Assert.Single(_store.All).IsDirty);
        Assert.Equal(new SyncState(Dataset, 9), await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task A_run_does_not_continue_with_the_data_set_of_another_server()
    {
        await OtherTabStores(5);
        var otherServer = new SyncState(Guid.CreateVersion7(), 0);
        _store.AfterApply = () =>
        {
            _store.AfterApply = null;
            _ = _store.ResetSyncAsync(new SyncState(Dataset, 6), otherServer);
        };
        var client = Client((_, _) => Task.FromResult(new SyncResponse(Dataset, false, 6, true, [At(Today, 8)])));

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 1), result);
        Assert.Single(_requests);
        Assert.Equal(otherServer, await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task Entries_which_were_read_after_another_tab_has_synced_are_not_sent()
    {
        await OtherTabStores(5, At(Today, 8));
        _store.BeforeDirtyRead = () => _ = _store.ResetSyncAsync(new SyncState(Dataset, 5), new SyncState(Guid.CreateVersion7(), 0));
        var client = Client((_, _) => Task.FromResult(Ok(6)));

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 0), await client.SyncAsync(Settings));
        Assert.Empty(_requests);
        Assert.True(Assert.Single(_store.All).IsDirty);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_request_is_not_sent_if_the_settings_have_changed_before_its_entries_were_read(int request)
    {
        var stored = Settings;
        var reads = 0;
        _store.BeforeDirtyRead = () =>
        {
            if (++reads == request)
            {
                stored = Settings with { ServerUrl = "https://other.test", ApiKey = "other-key" };
                _ = _store.PutLocalAsync(At(Today, 8));
            }
        };
        var client = Client((_, number) => Task.FromResult(new SyncResponse(Dataset, false, number, true, [])));

        var result = await client.SyncAsync(Settings, () => Task.FromResult(stored));

        Assert.Equal(SyncStatus.Busy, result.Status);
        Assert.Equal(request - 1, _requests.Count);
        Assert.True(Assert.Single(_store.All).IsDirty);
    }

    [Fact]
    public async Task A_cursor_before_the_present_one_is_not_accepted()
    {
        await OtherTabStores(5);
        var client = Client((_, _) => Task.FromResult(Ok(4, At(Today, 8))));

        Assert.Equal(SyncStatus.InvalidResponse, (await client.SyncAsync(Settings)).Status);
        Assert.Empty(_store.All);
        Assert.Equal(new SyncState(Dataset, 5), await _store.GetSyncStateAsync());
    }

    private sealed class Handler(LateResponseTests test, Func<SyncRequest, int, Task<SyncResponse>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            test._requests.Add(JsonSerializer.Deserialize(body, CoreJsonContext.Default.SyncRequest)!);
            var response = await respond(test._requests[^1], test._requests.Count);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(response, CoreJsonContext.Default.SyncResponse), Encoding.UTF8, "application/json"),
            };
        }
    }
}
