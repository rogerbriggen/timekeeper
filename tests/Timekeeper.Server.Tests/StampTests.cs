using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

public sealed class SqliteStampTests() : StampTests(new TempDatabase());

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerStampTests(SqlServerFixture server) : StampTests(server.EmptyDatabase());

public abstract class StampTests : IDisposable
{
    private readonly ITestDatabase _database;
    private readonly TestServer _server;
    private readonly HttpClient _client;

    private protected StampTests(ITestDatabase database)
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

    private async Task<HttpResponseMessage> PostAsync(string? body, string? contentType)
    {
        HttpContent? content = null;
        if (body is not null)
        {
            content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            content.Headers.ContentType = contentType is null ? null : MediaTypeHeaderValue.Parse(contentType);
        }

        using (content)
        {
            return await _client.PostAsync(ApiRoutes.Stamps, content);
        }
    }

    private async Task<TimeEntry> StampAsync(string? body = null, string? contentType = "application/json")
    {
        using var response = await PostAsync(body, contentType);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = (await response.Content.ReadFromJsonAsync(CoreJsonContext.Default.TimeEntry))!;
        Assert.True(TimeEntryValidator.IsValid(entry));
        return entry;
    }

    [SkippableTheory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("", "application/json")]
    [InlineData("", "application/x-www-form-urlencoded")]
    [InlineData("{}", "application/json")]
    [InlineData("{}", "text/plain")]
    public async Task WithoutATimeTheCurrentMinuteOfTheConfiguredZoneIsUsed(string? body, string? contentType)
    {
        var entry = await StampAsync(body, contentType);

        Assert.Equal(new DateTimeOffset(2026, 12, 24, 8, 15, 0, TimeSpan.FromHours(1)), entry.Timestamp);
        Assert.Equal(TimeSpan.FromHours(1), entry.Timestamp!.Value.Offset);
        Assert.Equal(new DateOnly(2026, 12, 24), entry.Date);
        Assert.Equal(_server.Clock.Now, entry.ModifiedAt);
    }

    [SkippableTheory]
    [InlineData("2026-03-29T00:59:30Z", "2026-03-29T01:59:00+01:00")]
    [InlineData("2026-03-29T01:00:30Z", "2026-03-29T03:00:00+02:00")]
    [InlineData("2026-10-25T00:30:00Z", "2026-10-25T02:30:00+02:00")]
    [InlineData("2026-10-25T01:30:00Z", "2026-10-25T02:30:00+01:00")]
    [InlineData("2026-12-31T23:30:00Z", "2027-01-01T00:30:00+01:00")]
    public async Task DaylightSavingFollowsTheZone(string utc, string expected)
    {
        _server.Clock.Now = DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);

        var entry = await StampAsync();

        Assert.Equal(expected, entry.Timestamp!.Value.ToString("yyyy-MM-ddTHH:mm:sszzz"));
        Assert.Equal(expected[..10], entry.Date.ToString("yyyy-MM-dd"));
    }

    [SkippableFact]
    public async Task AGivenTimeKeepsItsOffsetAndIsCutToTheMinute()
    {
        var entry = await StampAsync("""{"time":"2026-05-01T23:59:59.999-07:00","note":"  Büro  "}""");

        Assert.Equal("2026-05-01T23:59:00-07:00", entry.Timestamp!.Value.ToString("yyyy-MM-ddTHH:mm:sszzz"));
        Assert.Equal(new DateOnly(2026, 5, 1), entry.Date);
        Assert.Equal("Büro", entry.Note);

        var synced = await _client.SyncAsync(null, 0);
        Assert.Equal(entry, Assert.Single(synced.Changes));
        Assert.Equal(1, synced.Cursor);
    }

    [SkippableFact]
    public async Task AnInactiveStampIsStoredAndSyncedAsSuch()
    {
        var entry = await StampAsync("""{"inactive":true,"note":"Geofence"}""");
        Assert.True(entry.IsInactive);
        Assert.False((await StampAsync("""{"inactive":false}""")).IsInactive);

        var synced = await _client.SyncAsync(null, 0);
        Assert.Equal(entry, synced.Changes[0]);

        var activated = new EntryFactory(_server.Clock).SetInactive(entry, false);
        await _client.SyncAsync(null, 0, activated);
        Assert.False((await _client.SyncAsync(null, 0)).Changes.Single(e => e.Id == entry.Id).IsInactive);
    }

    [SkippableTheory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"time":"tomorrow"}""")]
    [InlineData("""{"time":"2026-12-24T08:15:00"}""")]
    [InlineData("""{"Time":"2026-12-24"}""")]
    [InlineData("""{"inactive":"maybe"}""")]
    public async Task InvalidBodiesAreRejected(string body)
    {
        using var response = await PostAsync(body, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    public async Task ATooLongNoteIsRejected()
    {
        using var response = await PostAsync($$"""{"note":"{{new string('x', 501)}}"}""", "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty((await _client.SyncAsync(null, 0)).Changes);
    }
}
