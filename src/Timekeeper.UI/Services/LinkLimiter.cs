using Microsoft.Extensions.Logging;
using Timekeeper.Core.Storage;

namespace Timekeeper.UI.Services;

/// <summary>
/// Limits how many timestamps links add without asking. The app cannot tell a foreign link from one of the user, so this
/// limits what a foreign one can do.
/// </summary>
public sealed class LinkLimiter(ILinkStore store, TimeProvider time, ILogger<LinkLimiter> logger)
{
    public const int Max = 2;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Counts one timestamp. False if the user has to confirm it.</summary>
    public async Task<bool> TryUseAsync()
    {
        try
        {
            return await store.TryCountAsync(time.GetUtcNow(), Window, Max);
        }
        catch (Exception e)
        {
            // Without the counter there would be no limit, and asking loses nothing.
            logger.LogWarning(e, "The timestamps added by links could not be counted.");
            return false;
        }
    }
}
