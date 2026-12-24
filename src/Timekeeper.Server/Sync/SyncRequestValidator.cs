using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Sync;

public static class SyncRequestValidator
{
    /// <summary>The reason why the request is rejected, or null.</summary>
    public static string? Validate(SyncRequest? request)
    {
        if (request?.Changes is null)
        {
            return "The changes are missing.";
        }

        if (request.Cursor < 0)
        {
            return "The cursor must not be negative.";
        }

        if (request.Changes.Count > SyncLimits.PageSize)
        {
            return $"At most {SyncLimits.PageSize} changes are allowed per request.";
        }

        var ids = new HashSet<Guid>();
        foreach (var entry in request.Changes)
        {
            if (entry is null || !TimeEntryValidator.IsValid(entry))
            {
                return "An entry is invalid.";
            }

            if (!ids.Add(entry.Id))
            {
                return "An entry is contained more than once.";
            }
        }

        return null;
    }
}
