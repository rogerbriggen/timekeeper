using System.Net;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

public sealed class AuthTests : IDisposable
{
    private readonly TempDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-api-key-0123456789")]
    [InlineData("")]
    public async Task MissingOrWrongKeyIsUnauthorized(string? key)
    {
        await using var server = new TestServer(_database);
        using var client = server.CreateApiClient(key);

        using var sync = await client.PostSyncAsync(new SyncRequest(null, 0, []));
        using var stamp = await client.PostAsync(ApiRoutes.Stamps, null);

        Assert.Equal(HttpStatusCode.Unauthorized, sync.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stamp.StatusCode);
        Assert.Null(stamp.Headers.Location);
        Assert.Equal("application/problem+json", stamp.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task RightKeyIsAccepted()
    {
        await using var server = new TestServer(_database);
        using var client = server.CreateApiClient();

        using var response = await client.PostSyncAsync(new SyncRequest(null, 0, []));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(File.Exists(_database.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("anything-at-all-0123456789")]
    public async Task WithoutConfiguredKeyEveryApiCallIsRejected(string sent)
    {
        await using var server = new TestServer(_database, apiKey: "");
        using var client = server.CreateApiClient(sent);

        using var response = await client.PostSyncAsync(new SyncRequest(null, 0, []));
        using var health = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Theory]
    [InlineData("too-short", "Europe/Zurich", "default", "Timekeeper:ApiKey")]
    [InlineData(TestServer.Key, "Mars/Olympus", "default", "Timekeeper:TimeZone")]
    [InlineData(TestServer.Key, "Europe/Zurich", " ", "Timekeeper:UserId")]
    public async Task InvalidConfigurationStopsTheStart(string key, string zone, string user, string expected)
    {
        await using var server = new TestServer(_database, key, user, zone);

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient());

        Assert.Contains(expected, error.ToString());
        Assert.DoesNotContain("too-short", error.ToString());
    }

    [Fact]
    public async Task CorsAllowsOnlyConfiguredOrigins()
    {
        await using var server = new TestServer(_database, allowedOrigin: "https://app.example/");
        using var client = server.CreateClient();

        async Task<HttpResponseMessage> PreflightAsync(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, ApiRoutes.Sync);
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type,x-api-key");
            return await client.SendAsync(request);
        }

        using var allowed = await PreflightAsync("https://app.example");
        using var other = await PreflightAsync("https://evil.example");

        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal("https://app.example", Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.False(other.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
