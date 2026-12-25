using System.Net;
using Timekeeper.Core.Sync;
using static Timekeeper.Server.Tests.TestData;

namespace Timekeeper.Server.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerTests(SqlServerFixture sql) : IDisposable
{
    private readonly SqlServerTestDatabase _database = sql.CreateDatabase();

    public void Dispose() => _database.Dispose();

    [SkippableFact]
    public async Task OnlyAuthenticatedRequestsUseTheDatabase()
    {
        await using var server = new TestServer(_database);
        using var stranger = server.CreateApiClient(null);

        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync(ApiRoutes.Session)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostSyncAsync(new SyncRequest(null, 0, []))).StatusCode);
        Assert.Equal(0, _database.Execute("SELECT COUNT(*) FROM sys.tables"));

        using var client = server.CreateApiClient();
        await client.SyncAsync(null, 0);
        Assert.Equal(1, _database.Execute("SELECT COUNT(*) FROM Users"));
    }

    [SkippableFact]
    public async Task AWriteWaitsUntilThePausedDatabaseIsBack()
    {
        _database.SetOnline(false);
        await using var server = new TestServer(_database);
        using var client = server.CreateApiClient();

        var stamp = client.PostAsync(ApiRoutes.Stamps, null);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(stamp.IsCompleted);
        _database.SetOnline(true);

        using var response = await stamp;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Single((await client.SyncAsync(null, 0)).Changes);
    }

    [SkippableFact]
    public async Task AnUnusableDatabaseGives503WithoutDetails()
    {
        _database.Settings["Timekeeper:SqlServerConnectionString"] += ";Password=wrong-password";
        await using var server = new TestServer(_database);
        using var client = server.CreateApiClient();

        using var response = await client.PostSyncAsync(new SyncRequest(null, 0, []));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("login", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [SkippableFact]
    public async Task SeveralServersAndUsersCanStartAtTheSameTime()
    {
        // Azure starts the new instance before it stops the old one. The user ids differ only in the case.
        await using var first = new TestServer(_database);
        await using var second = new TestServer(_database);
        await using var other = new TestServer(_database, userId: "Default");
        HttpClient[] clients = [first.CreateApiClient(), second.CreateApiClient(), other.CreateApiClient()];

        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(() => clients[i % 3].SyncAsync(null, 0, Entries(5)))));

        var mine = await clients[1].SyncAsync(null, 0);
        var theirs = await clients[2].SyncAsync(null, 0);
        Assert.Equal((100, 100L), (mine.Changes.Count, mine.Cursor));
        Assert.Equal((50, 50L), (theirs.Changes.Count, theirs.Cursor));
        Assert.NotEqual(mine.DatasetId, theirs.DatasetId);
    }
}
