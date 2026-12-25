namespace Timekeeper.Core.Storage;

/// <summary>Remembers on this device when links have added a timestamp without asking. All open tabs share it.</summary>
public interface ILinkStore
{
    /// <summary>
    /// Counts one more timestamp and returns true, or returns false if there are already <paramref name="max"/> within the
    /// last <paramref name="window"/>. Atomic, so that two tabs cannot both use the last one. The store also reads the clock
    /// in this step: with an earlier time, a tab which was suspended could date back what others have counted since.
    /// A stored time in the future is therefore from before the clock was set back; it is treated as now.
    /// </summary>
    Task<bool> TryCountAsync(TimeSpan window, int max, CancellationToken ct = default);
}
