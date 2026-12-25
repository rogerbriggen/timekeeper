using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Tests;

internal sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal interface ITestDatabase : IDisposable
{
    /// <summary>The configuration with which the server uses this database.</summary>
    IEnumerable<KeyValuePair<string, string>> Settings { get; }
}

/// <summary>A database file in its own temporary directory.</summary>
internal sealed class TempDatabase : ITestDatabase
{
    private readonly string _directory = Directory.CreateTempSubdirectory("timekeeper-test-").FullName;

    // The sub directory does not exist yet; the server has to create it.
    public string Path => System.IO.Path.Combine(_directory, "data", "timekeeper.db");

    public IEnumerable<KeyValuePair<string, string>> Settings => [new("Timekeeper:DatabasePath", Path)];

    public void Dispose()
    {
        using (var connection = new SqliteConnection($"Data Source={Path};Default Timeout=30"))
        {
            SqliteConnection.ClearPool(connection);
        }

        Directory.Delete(_directory, recursive: true);
    }
}

internal sealed class TestServer(
    ITestDatabase database,
    string apiKey = TestServer.Key,
    string userId = "default",
    string timeZone = "Europe/Zurich",
    string? allowedOrigin = null,
    FakeEntra? entra = null,
    string stampApiKey = "") : WebApplicationFactory<Program>
{
    public const string Key = "test-api-key-0123456789";

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 24, 7, 15, 42, 123, TimeSpan.Zero));

    public HttpClient CreateApiClient(string? key = Key)
    {
        var client = CreateClient();
        if (key is not null)
        {
            client.DefaultRequestHeaders.Add(ApiRoutes.ApiKeyHeader, key);
        }

        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Timekeeper:ApiKey", apiKey);
        builder.UseSetting("Timekeeper:StampApiKey", stampApiKey);
        builder.UseSetting("Timekeeper:UserId", userId);
        builder.UseSetting("Timekeeper:TimeZone", timeZone);
        if (allowedOrigin is not null)
        {
            builder.UseSetting("Timekeeper:AllowedOrigins:0", allowedOrigin);
        }

        foreach (var (name, value) in database.Settings.Concat(entra?.Settings ?? []))
        {
            builder.UseSetting(name, value);
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            entra?.Configure(services);
        });
    }
}

internal static class TestData
{
    public static readonly DateOnly Day = new(2026, 12, 24);
    public static readonly DateTimeOffset Modified = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);

    public static TimeEntry Entry(Guid? id = null, DateTimeOffset? modified = null, string? note = null, bool deleted = false) => new()
    {
        Id = id ?? Guid.CreateVersion7(),
        Kind = EntryKind.Timestamp,
        Date = Day,
        Timestamp = new DateTimeOffset(2026, 12, 24, 8, 15, 0, TimeSpan.FromHours(1)),
        Note = note,
        ModifiedAt = modified ?? Modified,
        IsDeleted = deleted,
    };

    public static List<TimeEntry> Entries(int count) => [.. Enumerable.Range(0, count).Select(_ => Entry())];

    public static Task<HttpResponseMessage> PostSyncAsync(this HttpClient client, SyncRequest request) =>
        client.PostAsJsonAsync(ApiRoutes.Sync, request, CoreJsonContext.Default.SyncRequest);

    public static async Task<SyncResponse> SyncAsync(
        this HttpClient client, Guid? datasetId, long cursor, params IReadOnlyList<TimeEntry> changes)
    {
        using var response = await client.PostSyncAsync(new SyncRequest(datasetId, cursor, changes));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(CoreJsonContext.Default.SyncResponse))!;
    }
}
