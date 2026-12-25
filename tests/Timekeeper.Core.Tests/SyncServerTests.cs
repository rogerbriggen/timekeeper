using System.Net;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Core.Tests;

public class SyncServerTests
{
    private const string App = "https://time.example/";

    [Theory]
    [InlineData("https://sync.example", App)]
    [InlineData("https://192.168.1.5:8443/time", "http://nas:8080/")]
    [InlineData("http://localhost:5080", App)]
    [InlineData("HTTP://LOCALHOST:5080/time", App)]
    [InlineData("http://127.0.0.1", App)]
    [InlineData("http://localhost:5080", null)]
    [InlineData("http://nas:8080", "http://nas:8080/")]
    [InlineData("http://NAS:8080/time", "http://nas:8080/")]
    [InlineData("http://nas:80", "http://nas/")]
    [InlineData(" ", "http://nas:8080/")]
    [InlineData(null, "http://[::1]:5080/")]
    public void Https_the_own_server_and_this_device_are_allowed(string? server, string? app)
    {
        Assert.Equal(SyncServerError.None, Check(server, app, out var address));
        Assert.Equal(new Uri(string.IsNullOrWhiteSpace(server) ? app! : server), address);
    }

    [Theory]
    [InlineData("http://sync.example", App)]
    [InlineData("http://sync.example", null)]
    [InlineData("http://192.168.1.5:8080", App)]
    [InlineData("http://time.example", App)]
    [InlineData("http://nas:8081", "http://nas:8080/")]
    [InlineData("http://other:8080", "http://nas:8080/")]
    [InlineData("http://127.0.0.2", App)]
    [InlineData("http://[::1]:5080", App)]
    [InlineData("http://localhost.example", App)]
    [InlineData("http://app.localhost", App)]
    [InlineData("http://localhost:80@sync.example", App)]
    [InlineData("http://sync.example/localhost", App)]
    [InlineData("http://nas:8080@sync.example", "http://nas:8080/")]
    public void Other_servers_need_https(string server, string? app)
    {
        Assert.Equal(SyncServerError.NotEncrypted, Check(server, app, out var address));
        Assert.Null(address);
    }

    [Theory]
    [InlineData("sync.example", App)]
    [InlineData("/", App)]
    [InlineData("ftp://sync.example", App)]
    [InlineData("localhost:5080", App)]
    [InlineData(null, null)]
    public void Anything_else_is_no_server(string? server, string? app)
    {
        Assert.Equal(SyncServerError.Invalid, Check(server, app, out var address));
        Assert.Null(address);
    }

    [Theory]
    [InlineData("test-key")]
    [InlineData(null)]
    public async Task An_unencrypted_address_from_the_settings_is_reported_and_gets_nothing(string? key)
    {
        using var handler = new CountingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri(App) };
        var client = new SyncClient(http, new InMemoryEntryStore(), new SyncAuthenticator());

        var result = await client.SyncAsync(new SyncSettings { Enabled = true, ServerUrl = "http://sync.example", ApiKey = key });

        Assert.Equal(new SyncResult(SyncStatus.NotEncrypted, 0, 0), result);
        Assert.Equal(0, handler.Requests);
    }

    private static SyncServerError Check(string? server, string? app, out Uri? address) =>
        SyncServer.Check(server, app is null ? null : new Uri(app), out address);

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
