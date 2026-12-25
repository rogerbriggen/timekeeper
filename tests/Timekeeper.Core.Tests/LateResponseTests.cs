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
        var client = Client(async (_, number) =>
        {
            if (number > 1)
            {
                return Ok(7);
            }

            await OtherTabStores(7, newer);
            return Ok(6, old);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Success, 0, 0), result);
        Assert.Equal([5, 7], _requests.Select(r => r.Cursor));
        Assert.Equal(new StoredEntry(newer, false), Assert.Single(_store.All));
        Assert.Equal(new SyncState(Dataset, 7), await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task A_change_stays_dirty_until_its_response_is_accepted()
    {
        var entry = At(Today, 8);
        await _store.PutLocalAsync(entry);
        var client = Client(async (_, number) =>
        {
            if (number == 1)
            {
                await OtherTabStores(3);
            }

            return Ok(4);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Success, 1, 0), result);
        Assert.All(_requests, r => Assert.Equal(entry.Id, Assert.Single(r.Changes).Id));
        Assert.Equal(2, _requests.Count);
        Assert.False(Assert.Single(_store.All).IsDirty);
    }

    [Fact]
    public async Task A_late_reset_does_not_repeat_that_of_the_other_tab()
    {
        var entry = At(Today, 8);
        await _store.ApplySyncAsync([], [entry], null, new SyncState(Guid.NewGuid(), 42));
        var client = Client(async (_, number) =>
        {
            if (number > 1)
            {
                return Ok(9);
            }

            await OtherTabStores(9);
            return new SyncResponse(Dataset, true, 0, false, []);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Success, 0, 0), result);
        Assert.Equal(9, _requests[1].Cursor);
        Assert.False(Assert.Single(_store.All).IsDirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_run_which_never_gets_its_turn_ends(bool reset)
    {
        await _store.PutLocalAsync(At(Today, 8));
        var client = Client(async (_, number) =>
        {
            await OtherTabStores(number);
            return new SyncResponse(Dataset, reset, number, false, []);
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Busy, 0, 0), result);
        Assert.Equal(4, _requests.Count);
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
