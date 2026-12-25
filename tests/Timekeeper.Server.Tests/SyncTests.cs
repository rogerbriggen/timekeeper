using System.Net;
using System.Text;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using static Timekeeper.Server.Tests.TestData;

namespace Timekeeper.Server.Tests;

public sealed class SqliteSyncTests() : SyncTests(new TempDatabase());

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerSyncTests(SqlServerFixture server) : SyncTests(server.EmptyDatabase());

public abstract class SyncTests : IDisposable
{
    private readonly ITestDatabase _database;
    private readonly TestServer _server;
    private readonly HttpClient _client;

    private protected SyncTests(ITestDatabase database)
    {
        _database = database;
        _server = new TestServer(_database);
        _client = _server.CreateApiClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _database.Dispose();
    }

    [SkippableFact]
    public async Task NewEntriesRoundTripExactly()
    {
        var timestamp = Entry(modified: Modified.AddTicks(1234), note: "Zürich \U0001F600 \"x\"\0y");
        var duration = new TimeEntry
        {
            Id = Guid.CreateVersion7(),
            Kind = EntryKind.Duration,
            Date = Day,
            DurationMinutes = -30,
            ModifiedAt = Modified,
        };

        var pushed = await _client.SyncAsync(null, 0, timestamp, duration);
        var pulled = await _client.SyncAsync(pushed.DatasetId, 0);

        Assert.False(pushed.ResetRequired);
        Assert.Equal(2, pushed.Cursor);
        Assert.Equal([timestamp, duration], pulled.Changes);
        Assert.Equal(timestamp.ModifiedAt.UtcTicks, pulled.Changes[0].ModifiedAt.UtcTicks);
        Assert.Equal(TimeSpan.FromHours(1), pulled.Changes[0].Timestamp!.Value.Offset);
        Assert.Empty((await _client.SyncAsync(pushed.DatasetId, pushed.Cursor)).Changes);
    }

    [SkippableFact]
    public async Task NewerChangeWins()
    {
        var entry = Entry();
        var first = await _client.SyncAsync(null, 0, entry);
        var newer = entry with { Note = "newer", ModifiedAt = Modified.AddTicks(1) };

        var second = await _client.SyncAsync(first.DatasetId, first.Cursor, newer);

        Assert.Equal(2, second.Cursor);
        Assert.Equal(newer, Assert.Single(second.Changes));
    }

    [SkippableTheory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task LoserGetsTheServerVersionWithoutMovingTheCursor(int ticks)
    {
        var entry = Entry(note: "server");
        var first = await _client.SyncAsync(null, 0, entry);

        var second = await _client.SyncAsync(
            first.DatasetId, first.Cursor, entry with { Note = "loser", ModifiedAt = Modified.AddTicks(ticks) });

        Assert.Equal(first.Cursor, second.Cursor);
        Assert.False(second.HasMore);
        Assert.Equal(entry, Assert.Single(second.Changes));
    }

    [SkippableFact]
    public async Task RepeatedIdenticalPushReturnsNothing()
    {
        var entry = Entry();
        var first = await _client.SyncAsync(null, 0, entry);

        var second = await _client.SyncAsync(first.DatasetId, first.Cursor, entry);

        Assert.Equal(first.Cursor, second.Cursor);
        Assert.Empty(second.Changes);
    }

    [SkippableFact]
    public async Task OtherOffsetOfTheSameInstantIsReturned()
    {
        var entry = Entry();
        var first = await _client.SyncAsync(null, 0, entry);
        var sameInstant = entry with { Timestamp = entry.Timestamp!.Value.ToOffset(TimeSpan.FromHours(2)) };

        var second = await _client.SyncAsync(first.DatasetId, first.Cursor, sameInstant);

        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(second.Changes).Timestamp!.Value.Offset);
    }

    [SkippableFact]
    public async Task TombstonesAreKeptAndDelivered()
    {
        var entry = Entry();
        var first = await _client.SyncAsync(null, 0, entry);
        await _client.SyncAsync(
            first.DatasetId, first.Cursor, entry with { IsDeleted = true, ModifiedAt = Modified.AddSeconds(1) });

        var all = await _client.SyncAsync(null, 0);

        Assert.True(Assert.Single(all.Changes).IsDeleted);
    }

    [SkippableFact]
    public async Task PagingNeverSkipsEntriesOfAnotherDevice()
    {
        var other = Entries(SyncLimits.PageSize);
        var start = await _client.SyncAsync(null, 0, other);
        await _client.SyncAsync(start.DatasetId, start.Cursor, Entries(10));

        // This device has seen nothing yet and pushes while there are two pages to fetch.
        var own = Entries(SyncLimits.PageSize);
        var page = await _client.SyncAsync(start.DatasetId, 0, own);
        var received = page.Changes.Select(e => e.Id).ToList();
        Assert.True(page.HasMore);
        Assert.Equal(SyncLimits.PageSize, page.Cursor);

        // Another device writes between two pages.
        var between = Entry();
        await _client.SyncAsync(start.DatasetId, start.Cursor, between);
        while (page.HasMore)
        {
            page = await _client.SyncAsync(start.DatasetId, page.Cursor);
            Assert.True(page.Changes.Count <= SyncLimits.PageSize);
            received.AddRange(page.Changes.Select(e => e.Id));
        }

        Assert.Equal(2 * SyncLimits.PageSize + 11, received.Distinct().Count());
        Assert.Contains(between.Id, received);
        Assert.Equal(2 * SyncLimits.PageSize + 11, page.Cursor);
    }

    [SkippableFact]
    public async Task ResetIsRequiredForAnotherDataSetOrACursorWithoutOne()
    {
        var first = await _client.SyncAsync(null, 0, Entry());

        foreach (var (dataset, cursor) in new (Guid?, long)[]
        {
            (Guid.NewGuid(), 0),
            (null, 1),
            (first.DatasetId, first.Cursor + 1),
        })
        {
            var response = await _client.SyncAsync(dataset, cursor, Entry());

            Assert.True(response.ResetRequired);
            Assert.Equal(first.DatasetId, response.DatasetId);
            Assert.Equal(0, response.Cursor);
            Assert.False(response.HasMore);
            Assert.Empty(response.Changes);
        }

        // Nothing was stored, and after the reset the same id with cursor 0 is accepted.
        var after = await _client.SyncAsync(first.DatasetId, 0);
        Assert.False(after.ResetRequired);
        Assert.Single(after.Changes);
    }

    [SkippableFact]
    public async Task ResetOnTheFirstContactKeepsTheDataSetId()
    {
        var first = await _client.SyncAsync(Guid.NewGuid(), 5);
        var second = await _client.SyncAsync(null, 0);

        Assert.True(first.ResetRequired);
        Assert.Equal(first.DatasetId, second.DatasetId);
    }

    [SkippableFact]
    public async Task InvalidRequestsAreRejected()
    {
        var entry = Entry();
        SyncRequest[] requests =
        [
            new(null, 0, Entries(SyncLimits.PageSize + 1)),
            new(null, -1, []),
            new(null, 0, null!),
            new(null, 0, [null!]),
            new(null, 0, [entry with { Date = Day.AddDays(1) }]),
            new(null, 0, [entry, entry]),
            new(null, 0, [entry with { Note = new string('x', TimeEntry.MaxNoteLength + 1) }]),
        ];

        foreach (var request in requests)
        {
            using var response = await _client.PostSyncAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        Assert.Empty((await _client.SyncAsync(null, 0)).Changes);
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"cursor":0,"changes":[{"id":"not-a-guid"}]}""")]
    public async Task MalformedBodiesAreRejected(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await _client.PostAsync(ApiRoutes.Sync, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    public async Task AFullPageOfTheLargestEntriesFitsIntoTheBodyLimit()
    {
        var entries = Entries(SyncLimits.PageSize)
            .Select(e => e with { Note = new string('ü', TimeEntry.MaxNoteLength) })
            .ToList();
        using var content = System.Net.Http.Json.JsonContent.Create(
            new SyncRequest(Guid.NewGuid(), long.MaxValue, entries), CoreJsonContext.Default.SyncRequest);

        await content.LoadIntoBufferAsync();

        Assert.InRange((await content.ReadAsByteArrayAsync()).Length, 1_000_000, Sync.SyncEndpoint.MaxBodySize);
        var response = await _client.SyncAsync(null, 0, entries);
        Assert.Equal(SyncLimits.PageSize, response.Changes.Count);
    }

    [SkippableFact]
    public async Task UsersDoNotSeeEachOthersEntries()
    {
        var entry = Entry(note: "mine");
        var mine = await _client.SyncAsync(null, 0, entry);
        await using var server = new TestServer(_database, userId: "someone-else");
        using var client = server.CreateApiClient();

        var theirs = await client.SyncAsync(null, 0, entry with { Note = "theirs" });

        Assert.NotEqual(mine.DatasetId, theirs.DatasetId);
        Assert.Equal(1, theirs.Cursor);
        Assert.Equal("theirs", Assert.Single(theirs.Changes).Note);
        Assert.Equal("mine", Assert.Single((await _client.SyncAsync(null, 0)).Changes).Note);
    }

    [SkippableFact]
    public async Task ConcurrentRequestsGetUniqueGaplessRevisions()
    {
        // The very first requests also race for the creation of the user.
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            if (i % 4 == 0)
            {
                using var stamp = await _client.PostAsync(ApiRoutes.Stamps, null);
                stamp.EnsureSuccessStatusCode();
                return null;
            }

            return await _client.SyncAsync(null, 0, Entries(5));
        })));

        var datasets = responses.OfType<SyncResponse>().Select(r => r.DatasetId).Distinct();
        var dataset = Assert.Single(datasets);
        const int Total = 15 * 5 + 5;

        // Each page ends exactly at the number of entries so far only if no revision is missing or double.
        var all = await _client.SyncAsync(dataset, 0);
        Assert.Equal(Total, all.Changes.Count);
        Assert.Equal(Total, all.Cursor);
        Assert.Equal(10, (await _client.SyncAsync(dataset, Total - 10)).Changes.Count);
    }
}
