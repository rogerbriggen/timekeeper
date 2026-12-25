namespace Timekeeper.Core.Storage;

/// <summary>Remembers on this device when links have added a timestamp without asking. All open tabs share it.</summary>
public interface ILinkStore
{
    /// <summary>
    /// Counts one more timestamp and returns true, or returns false if there are already <paramref name="max"/> within the
    /// <paramref name="window"/> before <paramref name="now"/>. Atomic, so that two tabs cannot both use the last one.
    /// A stored time after <paramref name="now"/> comes from before the clock was set back; it is treated as now.
    /// </summary>
    Task<bool> TryCountAsync(DateTimeOffset now, TimeSpan window, int max, CancellationToken ct = default);
}
