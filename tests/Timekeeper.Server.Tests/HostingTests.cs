using System.Net;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

public sealed class HostingTests : IDisposable
{
    private readonly TempDatabase _database = new();
    private readonly TestServer _server;
    private readonly HttpClient _client;

    public HostingTests()
    {
        _server = new TestServer(_database);
        _client = _server.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _database.Dispose();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/add?time=08:15&note=x")]
    [InlineData("/week/2026-12-24")]
    public async Task AppAndDeepLinksGiveUncachedHtml(string path)
    {
        using var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Theory]
    [InlineData("/service-worker.js")]
    [InlineData("/manifest.webmanifest")]
    public async Task UpdateRelevantFilesAreNotCached(string path)
    {
        using var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("GET", "/api/unknown")]
    [InlineData("POST", "/api/v2/sync")]
    [InlineData("GET", "/api")]
    [InlineData("GET", ApiRoutes.Sync)]
    public async Task UnknownApiPathsGiveJsonNotFound(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task HealthIsAnonymous()
    {
        Assert.Equal("Healthy", await _client.GetStringAsync("/health"));
    }
}
