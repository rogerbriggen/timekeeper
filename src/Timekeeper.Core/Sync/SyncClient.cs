using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.Core.Sync;

public enum SyncStatus
{
    Success,
    NotConfigured,

    /// <summary>The server needs HTTPS. Nothing was sent.</summary>
    NotEncrypted,
    Offline,
    Unauthorized,
    ServerError,
    InvalidResponse,
}

/// <param name="Pushed">Local changes the backend has processed, also if a later request failed.</param>
/// <param name="Received">Entries received from the backend.</param>
public sealed record SyncResult(SyncStatus Status, int Pushed, int Received);

/// <summary>Synchronizes the local store with the backend. Use one instance per store.</summary>
public sealed class SyncClient(HttpClient http, IEntryStore store, ISyncAuthenticator auth)
{
    // Far more than any real data set needs; only protects against a faulty backend.
    private const int MaxRequests = 10_000;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<SyncResult> SyncAsync(SyncSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled)
        {
            return new SyncResult(SyncStatus.NotConfigured, 0, 0);
        }

        // Also checked here and not only when the address is entered, because it can be stored since before this rule.
        var error = SyncServer.Check(settings.ServerUrl, http.BaseAddress, out var server);
        if (error == SyncServerError.NotEncrypted)
        {
            return new SyncResult(SyncStatus.NotEncrypted, 0, 0);
        }

        if (server is null || !auth.IsConfigured(settings))
        {
            return new SyncResult(SyncStatus.NotConfigured, 0, 0);
        }

        await _gate.WaitAsync(ct);
        try
        {
            return await RunAsync(Endpoint(server), settings, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncResult> RunAsync(Uri endpoint, SyncSettings settings, CancellationToken ct)
    {
        var pushed = 0;
        var received = 0;
        var reset = false;
        (long Cursor, List<(Guid, DateTimeOffset)> Dirty)? previous = null;

        SyncResult Result(SyncStatus status) => new(status, pushed, received);

        for (var i = 0; i < MaxRequests; i++)
        {
            ct.ThrowIfCancellationRequested();
            var state = await store.GetSyncStateAsync(ct);
            var dirty = await store.GetDirtyAsync(SyncLimits.PageSize, ct);
            var cursor = state?.Cursor ?? 0;
            var keys = dirty.Select(e => (e.Id, e.ModifiedAt)).ToList();

            // Sending the same request again would not lead anywhere.
            if (previous is { } last && last.Cursor == cursor && last.Dirty.SequenceEqual(keys))
            {
                return Result(SyncStatus.InvalidResponse);
            }

            var (status, response) = await PostAsync(endpoint, settings, new SyncRequest(state?.DatasetId, cursor, dirty), ct);
            if (response is null)
            {
                return Result(status);
            }

            if (response.ResetRequired)
            {
                if (reset)
                {
                    return Result(SyncStatus.ServerError);
                }

                reset = true;
                previous = null;
                await store.ResetSyncAsync(new SyncState(response.DatasetId, 0), ct);
                continue;
            }

            // A backend which has another data set has to ask for a reset first.
            if (state is not null && state.DatasetId != response.DatasetId)
            {
                return Result(SyncStatus.InvalidResponse);
            }

            await store.ApplySyncAsync(dirty, response.Changes, new SyncState(response.DatasetId, response.Cursor), ct);
            pushed += dirty.Count;
            received += response.Changes.Count;

            if (!response.HasMore && dirty.Count < SyncLimits.PageSize)
            {
                return Result(SyncStatus.Success);
            }

            previous = (cursor, keys);
        }

        return Result(SyncStatus.InvalidResponse);
    }

    /// <summary>The response is null if and only if the status is not <see cref="SyncStatus.Success"/>.</summary>
    private async Task<(SyncStatus Status, SyncResponse? Response)> PostAsync(
        Uri endpoint, SyncSettings settings, SyncRequest body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(body, CoreJsonContext.Default.SyncRequest),
            };
            await auth.AuthenticateAsync(request, settings, ct);
            using var response = await http.SendAsync(request, ct);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (SyncStatus.Unauthorized, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return (SyncStatus.ServerError, null);
            }

            await using var content = await response.Content.ReadAsStreamAsync(ct);
            var result = await JsonSerializer.DeserializeAsync(content, CoreJsonContext.Default.SyncResponse, ct);
            return IsPlausible(result) ? (SyncStatus.Success, result) : (SyncStatus.InvalidResponse, null);
        }
        catch (JsonException)
        {
            return (SyncStatus.InvalidResponse, null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            return (SyncStatus.Offline, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient reports its timeout as a cancellation.
            return (SyncStatus.Offline, null);
        }
    }

    private static bool IsPlausible(SyncResponse? response) =>
        response is { Changes: not null, Cursor: >= 0 }
        && response.DatasetId != Guid.Empty
        && response.Changes.All(TimeEntryValidator.IsValid);

    private static Uri Endpoint(Uri server) => new(server.GetLeftPart(UriPartial.Path).TrimEnd('/') + ApiRoutes.Sync);
}
