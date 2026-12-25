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
    Offline,
    Unauthorized,

    /// <summary>Another tab synchronizes the same store. The local changes stay dirty until the next run.</summary>
    Busy,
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

    // Each time another tab has made progress, so more than a few in one run mean that it does the work anyway.
    private const int MaxConflicts = 3;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<SyncResult> SyncAsync(SyncSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled || !auth.IsConfigured(settings) || Endpoint(settings) is not { } endpoint)
        {
            return new SyncResult(SyncStatus.NotConfigured, 0, 0);
        }

        await _gate.WaitAsync(ct);
        try
        {
            return await RunAsync(endpoint, settings, ct);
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
        var conflicts = 0;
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

                if (await store.ResetSyncAsync(state, new SyncState(response.DatasetId, 0), ct))
                {
                    reset = true;
                }
                else if (++conflicts > MaxConflicts)
                {
                    return Result(SyncStatus.Busy);
                }

                previous = null;
                continue;
            }

            // A backend which has another data set has to ask for a reset first.
            // Within a data set the cursor never goes back.
            if ((state is not null && state.DatasetId != response.DatasetId) || response.Cursor < cursor)
            {
                return Result(SyncStatus.InvalidResponse);
            }

            if (!await store.ApplySyncAsync(dirty, response.Changes, state, new SyncState(response.DatasetId, response.Cursor), ct))
            {
                // Another tab has synced in the meantime. The response is based on an old state, so ask again with the new one.
                if (++conflicts > MaxConflicts)
                {
                    return Result(SyncStatus.Busy);
                }

                previous = null;
                continue;
            }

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

    private Uri? Endpoint(SyncSettings settings)
    {
        var address = http.BaseAddress;
        if (!string.IsNullOrWhiteSpace(settings.ServerUrl)
            && !Uri.TryCreate(settings.ServerUrl.Trim(), UriKind.Absolute, out address))
        {
            return null;
        }

        if (address is null || !address.IsAbsoluteUri || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return new Uri(address.GetLeftPart(UriPartial.Path).TrimEnd('/') + ApiRoutes.Sync);
    }
}
