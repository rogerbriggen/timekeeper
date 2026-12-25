using System.Net;
using Microsoft.AspNetCore.Hosting;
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
    [InlineData("/")]
    [InlineData("/service-worker.js")]
    [InlineData("/api/unknown")]
    [InlineData("/health")]
    public async Task Every_response_restricts_what_a_page_may_do(string path)
    {
        using var response = await _client.GetAsync(path);

        var policy = Directives(response);
        Assert.Equal("'none'", policy["default-src"]);
        Assert.Equal("'self' 'wasm-unsafe-eval'", policy["script-src"]);
        Assert.Equal("'self'", policy["style-src"]);
        Assert.Equal("'none'", policy["object-src"]);
        Assert.Equal("'self'", policy["base-uri"]);
        Assert.Equal("'none'", policy["frame-ancestors"]);
        Assert.Contains("camera=()", Assert.Single(response.Headers.GetValues("Permissions-Policy")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production", "'self' https: http://localhost:* http://127.0.0.1:*")]
    [InlineData("Development", "'self' https: http://localhost:* http://127.0.0.1:* ws://localhost:* wss://localhost:*")]
    public async Task The_app_may_connect_to_any_server_with_https_but_with_http_only_to_this_device(string environment, string sources)
    {
        await using var server = _server.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        using var client = server.CreateClient();

        using var response = await client.GetAsync("/");

        Assert.Equal(sources, Directives(response)["connect-src"]);
    }

    [Theory]
    [InlineData("https://time.example", true)]
    [InlineData("http://time.example", false)]
    [InlineData("https://localhost", false)]
    [InlineData("https://127.0.0.1", false)]
    public async Task Https_is_enforced_only_where_it_is_used_and_not_for_localhost(string address, bool isEnforced)
    {
        using var response = await _client.GetAsync(new Uri(new Uri(address), "/"));

        AssertHsts(response, isEnforced);
    }

    [Theory]
    [InlineData("https", true)]
    [InlineData("http", false)]
    public async Task Behind_a_proxy_the_scheme_of_the_original_request_counts(string scheme, bool isEnforced)
    {
        // What ASPNETCORE_FORWARDEDHEADERS_ENABLED sets.
        await using var server = _server.WithWebHostBuilder(builder => builder.UseSetting("FORWARDEDHEADERS_ENABLED", "true"));
        using var client = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://time.example/");
        request.Headers.Add("X-Forwarded-Proto", scheme);

        using var response = await client.SendAsync(request);

        AssertHsts(response, isEnforced);
    }

    private static void AssertHsts(HttpResponseMessage response, bool isEnforced)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(isEnforced, response.Headers.TryGetValues("Strict-Transport-Security", out var values));
        if (isEnforced)
        {
            Assert.Equal("max-age=31536000", Assert.Single(values!));
        }
    }

    private static Dictionary<string, string> Directives(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Content-Security-Policy"))
            .Split("; ")
            .Select(directive => directive.Split(' ', 2))
            .ToDictionary(parts => parts[0], parts => parts[1]);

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
