using Timekeeper.Core.Model;

namespace Timekeeper.Core.Sync;

/// <summary>Adds the credentials to a request to the backend.</summary>
public interface ISyncAuthenticator
{
    /// <summary>False if the settings lack what is needed to authenticate.</summary>
    bool IsConfigured(SyncSettings settings) => true;

    ValueTask AuthenticateAsync(HttpRequestMessage request, SyncSettings settings, CancellationToken ct);
}

public sealed class ApiKeyAuthenticator : ISyncAuthenticator
{
    public bool IsConfigured(SyncSettings settings)
    {
        var key = settings.ApiKey?.Trim();

        // Only printable ASCII can be sent in a header.
        return !string.IsNullOrEmpty(key) && key.All(c => c is >= ' ' and <= '~');
    }

    public ValueTask AuthenticateAsync(HttpRequestMessage request, SyncSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);
        request.Headers.Add(ApiRoutes.ApiKeyHeader, settings.ApiKey?.Trim());
        return ValueTask.CompletedTask;
    }
}
