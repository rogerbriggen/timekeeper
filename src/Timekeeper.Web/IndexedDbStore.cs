using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;

// Interop errors are meant to reach the caller, which reports them to the user.
#pragma warning disable BL0016

namespace Timekeeper.Web;

/// <param name="ActiveDate">The date for entries which count (neither deleted nor inactive), for the index of the first day.</param>
/// <param name="Modified">ModifiedAt as ticks with fixed width; JavaScript numbers cannot hold them exactly.</param>
internal sealed record EntryRecord(
    string Id,
    string Date,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveDate,
    string Modified,
    string Json);

internal sealed record PushedKey(string Id, string Modified);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(EntryRecord))]
[JsonSerializable(typeof(List<EntryRecord>))]
[JsonSerializable(typeof(List<PushedKey>))]
internal sealed partial class StoreJsonContext : JsonSerializerContext;

internal sealed class IndexedDbStore(IJSRuntime js) : IEntryStore, ISettingsStore, ILinkStore
{
    private const string SettingsKey = "settings";
    private const string SyncKey = "sync";

    // Each time another tab has saved something, which happens only when the user changes a setting.
    private const int MaxAttempts = 10;

    private Task<IJSObjectReference>? _module;

    public async Task<IReadOnlyList<TimeEntry>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        ReadEntries(await InvokeAsync<string>("getRange", ct, Iso(from), Iso(to)));

    public async Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default) =>
        await InvokeAsync<string?>("get", ct, id.ToString()) is { } json
            ? JsonSerializer.Deserialize(json, CoreJsonContext.Default.TimeEntry)
            : null;

    public async Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default) =>
        await InvokeAsync<string?>("getFirstDate", ct) is { } date
            ? DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    public async Task PutLocalAsync(TimeEntry entry, CancellationToken ct = default) =>
        await InvokeVoidAsync("put", ct, JsonSerializer.Serialize(Record(entry), StoreJsonContext.Default.EntryRecord));

    public Task<bool> TryReplaceLocalAsync(TimeEntry entry, DateTimeOffset expectedModifiedAt, CancellationToken ct = default) =>
        InvokeAsync<bool>("replace", ct, JsonSerializer.Serialize(Record(entry), StoreJsonContext.Default.EntryRecord), Ticks(expectedModifiedAt));

    public async Task<IReadOnlyList<TimeEntry>> GetDirtyAsync(int max, CancellationToken ct = default) =>
        ReadEntries(await InvokeAsync<string>("getDirty", ct, max));

    public Task<bool> ApplySyncAsync(
        IReadOnlyList<TimeEntry> pushed, IReadOnlyList<TimeEntry> received, SyncState? expected, SyncState state, CancellationToken ct = default) =>
        InvokeAsync<bool>(
            "applySync",
            ct,
            JsonSerializer.Serialize([.. pushed.Select(e => new PushedKey(e.Id.ToString(), Ticks(e.ModifiedAt)))], StoreJsonContext.Default.ListPushedKey),
            JsonSerializer.Serialize([.. received.Select(Record)], StoreJsonContext.Default.ListEntryRecord),
            Json(expected),
            Json(state));

    public async Task<SyncState?> GetSyncStateAsync(CancellationToken ct = default) =>
        await InvokeAsync<string?>("getMeta", ct, SyncKey) is { } json
            ? JsonSerializer.Deserialize(json, CoreJsonContext.Default.SyncState)
            : null;

    public Task<bool> ResetSyncAsync(SyncState? expected, SyncState state, CancellationToken ct = default) =>
        InvokeAsync<bool>("resetSync", ct, Json(expected), Json(state));

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default) =>
        ReadSettings(await InvokeAsync<string?>("getMeta", ct, SettingsKey));

    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken ct = default)
    {
        for (var i = 0; i < MaxAttempts; i++)
        {
            // Compared as text later, because an older version of the app may have written other JSON for the same settings.
            var stored = await InvokeAsync<string?>("getMeta", ct, SettingsKey);
            var current = ReadSettings(stored);
            var updated = change(current);
            var json = Json(updated);
            if (json == Json(current) || await InvokeAsync<bool>("replaceMeta", ct, SettingsKey, json, stored))
            {
                return updated;
            }
        }

        throw new InvalidOperationException("The settings were not saved, because other tabs keep changing them.");
    }

    public Task<bool> TryCountAsync(TimeSpan window, int max, CancellationToken ct = default) =>
        InvokeAsync<bool>("countLink", ct, (long)window.TotalMilliseconds, max);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Ticks(DateTimeOffset modifiedAt) => modifiedAt.UtcTicks.ToString("D19", CultureInfo.InvariantCulture);

    private static EntryRecord Record(TimeEntry entry) => new(
        entry.Id.ToString(),
        Iso(entry.Date),
        entry.IsDeleted || entry.IsInactive ? null : Iso(entry.Date),
        Ticks(entry.ModifiedAt),
        JsonSerializer.Serialize(entry, CoreJsonContext.Default.TimeEntry));

    private static string? Json(SyncState? state) =>
        state is null ? null : JsonSerializer.Serialize(state, CoreJsonContext.Default.SyncState);

    private static string Json(AppSettings settings) => JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings);

    private static AppSettings ReadSettings(string? json) =>
        json is null ? new AppSettings() : JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppSettings) ?? new AppSettings();

    private static List<TimeEntry> ReadEntries(string json) =>
        JsonSerializer.Deserialize(json, CoreJsonContext.Default.ListTimeEntry) ?? [];

    private Task<IJSObjectReference> Module => _module is { IsFaulted: false }
        ? _module
        : _module = js.InvokeAsync<IJSObjectReference>("import", "./js/store.js").AsTask();

    private async Task<T> InvokeAsync<T>(string function, CancellationToken ct, params object?[] args) =>
        await (await Module).InvokeAsync<T>(function, ct, args);

    private async Task InvokeVoidAsync(string function, CancellationToken ct, params object?[] args) =>
        await (await Module).InvokeVoidAsync(function, ct, args);
}
