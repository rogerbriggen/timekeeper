using System.Net;
using System.Text;
using System.Text.Json;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class SyncClientTests
{
    private static readonly Guid Dataset = Guid.CreateVersion7();
    private static readonly SyncSettings Settings = new() { Enabled = true, ServerUrl = "https://example.test", ApiKey = "test-key" };

    private readonly InMemoryEntryStore _store = new();
    private readonly List<(Uri Uri, string? Key, SyncRequest Body)> _requests = [];

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    private SyncClient Client(Func<SyncRequest, SyncResponse> respond, string? baseAddress = null) => Raw(
        async (request, ct) =>
        {
            var body = JsonSerializer.Deserialize(await request.Content!.ReadAsStringAsync(ct), CoreJsonContext.Default.SyncRequest)!;
            _requests.Add((request.RequestUri!, request.Headers.TryGetValues(ApiRoutes.ApiKeyHeader, out var v) ? v.Single() : null, body));
            return Json(JsonSerializer.Serialize(respond(body), CoreJsonContext.Default.SyncResponse));
        },
        baseAddress);

    private SyncClient Raw(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond, string? baseAddress = null) =>
        new(
            new HttpClient(new Handler(respond)) { BaseAddress = baseAddress is null ? null : new Uri(baseAddress) },
            _store,
            new ApiKeyAuthenticator());

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static SyncResponse Ok(long cursor, bool hasMore = false, params TimeEntry[] changes) =>
        new(Dataset, false, cursor, hasMore, changes);

    private async Task AddLocal(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await _store.PutLocalAsync(Amount(Today, 1));
        }
    }

    [Fact]
    public async Task PushesInPagesAndPullsWhileThereIsMore()
    {
        await AddLocal(501);
        var remote = At(Today, 8);
        var client = Client(r => r.Cursor switch
        {
            0 => Ok(500),
            500 => Ok(501, hasMore: true),
            _ => Ok(502, changes: remote),
        });

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Success, 501, 1), result);
        Assert.Equal([500, 1, 0], _requests.Select(r => r.Body.Changes.Count));
        Assert.Null(_requests[0].Body.DatasetId);
        Assert.Equal(Dataset, _requests[1].Body.DatasetId);
        Assert.Equal("test-key", _requests[0].Key);
        Assert.All(_store.All, s => Assert.False(s.IsDirty));
        Assert.Equal(new SyncState(Dataset, 502), await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task ResetMarksEverythingDirtyAndStartsAgain()
    {
        var entry = At(Today, 8);
        await _store.ApplySyncAsync([], [entry], null, new SyncState(Guid.NewGuid(), 42));
        var client = Client(r => r.Cursor == 42 ? new SyncResponse(Dataset, true, 0, false, []) : Ok(1));

        var result = await client.SyncAsync(Settings);

        Assert.Equal(new SyncResult(SyncStatus.Success, 1, 0), result);
        Assert.Equal(0, _requests[1].Body.Cursor);
        Assert.Equal(entry.Id, Assert.Single(_requests[1].Body.Changes).Id);
    }

    [Fact]
    public async Task SecondResetIsAnError()
    {
        var client = Client(_ => new SyncResponse(Dataset, true, 0, false, []));

        Assert.Equal(SyncStatus.ServerError, (await client.SyncAsync(Settings)).Status);
        Assert.Equal(2, _requests.Count);
    }

    [Fact]
    public async Task StopsIfNothingProgresses()
    {
        var client = Client(_ => Ok(0, hasMore: true));

        Assert.Equal(SyncStatus.InvalidResponse, (await client.SyncAsync(Settings)).Status);
        Assert.Single(_requests);
    }

    [Theory]
    [InlineData("https://example.test", null, "https://example.test/api/v1/sync")]
    [InlineData("https://example.test/time/", null, "https://example.test/time/api/v1/sync")]
    [InlineData("http://example.test:8080/time", "https://other.test/", "http://example.test:8080/time/api/v1/sync")]
    [InlineData(null, "https://app.test/sub/", "https://app.test/sub/api/v1/sync")]
    [InlineData("  ", "https://app.test/", "https://app.test/api/v1/sync")]
    public async Task BuildsTheAddress(string? serverUrl, string? baseAddress, string expected)
    {
        var client = Client(_ => Ok(0), baseAddress);

        var result = await client.SyncAsync(Settings with { ServerUrl = serverUrl });

        Assert.Equal(SyncStatus.Success, result.Status);
        Assert.Equal(expected, _requests[0].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task IncompleteSettingsAreNotConfigured()
    {
        var client = Client(_ => Ok(0));
        SyncSettings[] settings =
        [
            Settings with { Enabled = false },
            Settings with { ApiKey = " " },
            Settings with { ApiKey = "a\nb" },
            Settings with { ServerUrl = "example.test" },
            Settings with { ServerUrl = "ftp://example.test" },
            Settings with { ServerUrl = "/relative" },
            Settings with { ServerUrl = null },
        ];

        foreach (var item in settings)
        {
            Assert.Equal(SyncStatus.NotConfigured, (await client.SyncAsync(item)).Status);
        }

        Assert.Empty(_requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "", SyncStatus.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, "", SyncStatus.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError, "", SyncStatus.ServerError)]
    [InlineData(HttpStatusCode.NotFound, "", SyncStatus.ServerError)]
    [InlineData(HttpStatusCode.OK, "<!DOCTYPE html><html></html>", SyncStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "", SyncStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "null", SyncStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "{}", SyncStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, """{"datasetId":"0190a0a0-0000-7000-8000-000000000000","cursor":1,"changes":[null]}""", SyncStatus.InvalidResponse)]
    public async Task ReportsFailures(HttpStatusCode code, string body, SyncStatus expected)
    {
        await AddLocal(1);
        var client = Raw((_, _) => Task.FromResult(Json(body, code)));

        Assert.Equal(expected, (await client.SyncAsync(Settings)).Status);
        Assert.True(Assert.Single(_store.All).IsDirty);
        Assert.Null(await _store.GetSyncStateAsync());
    }

    [Fact]
    public async Task NetworkErrorAndTimeoutAreOfflineButCancellationThrows()
    {
        var down = Raw((_, _) => throw new HttpRequestException("no network"));
        Assert.Equal(SyncStatus.Offline, (await down.SyncAsync(Settings)).Status);

        var timeout = Raw((_, _) => throw new TaskCanceledException("timeout", new TimeoutException()));
        Assert.Equal(SyncStatus.Offline, (await timeout.SyncAsync(Settings)).Status);

        using var cancel = new CancellationTokenSource();
        var cancelled = Raw((_, ct) =>
        {
            cancel.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Json(""));
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.SyncAsync(Settings, cancel.Token));
    }

    [Fact]
    public async Task ConcurrentCallsDoNotOverlap()
    {
        var release = new TaskCompletionSource();
        var calls = 0;
        var client = Raw(async (_, _) =>
        {
            calls++;
            await release.Task;
            return Json(JsonSerializer.Serialize(Ok(0), CoreJsonContext.Default.SyncResponse));
        });

        var first = client.SyncAsync(Settings);
        var second = client.SyncAsync(Settings);
        Assert.Equal(1, calls);

        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(2, calls);
    }
}
