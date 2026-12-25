using System.Net;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

/// <summary>The optional key which can only add timestamps.</summary>
public sealed class StampKeyTests : IDisposable
{
    private const string StampKey = "test-stamp-key-0123456789";

    private readonly TempDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private static async Task<HttpStatusCode> StampStatusAsync(HttpClient client)
    {
        using var response = await client.PostAsync(ApiRoutes.Stamps, null);
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> SyncStatusAsync(HttpClient client)
    {
        using var response = await client.PostSyncAsync(new SyncRequest(null, 0, []));
        return response.StatusCode;
    }

    [Fact]
    public async Task The_stamp_key_adds_timestamps_but_cannot_sync()
    {
        await using var server = new TestServer(_database, stampApiKey: StampKey);
        using var shortcut = server.CreateApiClient(StampKey);

        Assert.Equal(HttpStatusCode.Created, await StampStatusAsync(shortcut));

        using var sync = await shortcut.PostSyncAsync(new SyncRequest(null, 0, [TestData.Entry()]));
        Assert.Equal(HttpStatusCode.Unauthorized, sync.StatusCode);
        Assert.Equal("application/problem+json", sync.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_api_key_still_does_both_and_gets_the_same_data()
    {
        await using var server = new TestServer(_database, stampApiKey: StampKey);
        using var shortcut = server.CreateApiClient(StampKey);
        using var app = server.CreateApiClient();

        await StampStatusAsync(shortcut);

        Assert.Equal(HttpStatusCode.Created, await StampStatusAsync(app));
        Assert.Equal(2, (await app.SyncAsync(null, 0)).Changes.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("wrong-api-key-0123456789")]
    public async Task Another_key_is_rejected(string sent)
    {
        await using var server = new TestServer(_database, stampApiKey: StampKey);
        using var client = server.CreateApiClient(sent);

        Assert.Equal(HttpStatusCode.Unauthorized, await StampStatusAsync(client));
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(client));
    }

    [Fact]
    public async Task Both_keys_in_one_request_are_rejected()
    {
        await using var server = new TestServer(_database, stampApiKey: StampKey);
        using var client = server.CreateApiClient(StampKey);
        client.DefaultRequestHeaders.Add(ApiRoutes.ApiKeyHeader, TestServer.Key);

        Assert.Equal(HttpStatusCode.Unauthorized, await StampStatusAsync(client));
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(client));
    }

    [Fact]
    public async Task With_entra_the_stamp_key_is_enough_for_automations()
    {
        var entra = new FakeEntra();
        await using var server = new TestServer(_database, apiKey: "", entra: entra, stampApiKey: StampKey);
        using var shortcut = server.CreateApiClient(StampKey);
        using var browser = new Browser(server);
        await browser.SignInAsync(nonce => entra.Token(nonce));

        Assert.Equal(HttpStatusCode.Created, await StampStatusAsync(shortcut));
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(shortcut));

        // The session must not work for stamps, see AuthSetup.ApiKeyPolicy.
        using var stamp = await browser.SendAsync(HttpMethod.Post, ApiRoutes.Stamps);
        Assert.Equal(HttpStatusCode.Unauthorized, stamp.StatusCode);
    }

    [Theory]
    [InlineData("too-short")]
    [InlineData("not-ascii-schlüssel-0123456789")]
    [InlineData(TestServer.Key)]
    [InlineData(" " + TestServer.Key + " ")]
    public async Task An_invalid_stamp_key_stops_the_start(string key)
    {
        await using var server = new TestServer(_database, stampApiKey: key);

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient()).ToString();

        Assert.Contains("Timekeeper:StampApiKey", error);
        Assert.DoesNotContain(key.Trim(), error);
    }
}
