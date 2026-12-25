namespace Timekeeper.UI.Platform;

/// <summary>Coordinates the sync of all instances of the app which share one store, for example the tabs of a browser.</summary>
public interface ISyncLock
{
    /// <summary>
    /// Waits until no other instance syncs. Disposing the result lets the next one continue.
    /// The wait is limited, and there are hosts without such a lock. The caller must therefore not rely on being the only one.
    /// </summary>
    Task<IAsyncDisposable> AcquireAsync(CancellationToken ct = default);
}
