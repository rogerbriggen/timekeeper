using Microsoft.EntityFrameworkCore;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Data;

namespace Timekeeper.Server.Sync;

public sealed class SyncService(UserDataWriter writer, ILogger<SyncService> logger)
{
    /// <summary>The request must have passed <see cref="SyncRequestValidator"/>.</summary>
    public Task<SyncResponse> SyncAsync(string userId, SyncRequest request, CancellationToken ct) =>
        writer.ExecuteAsync(userId, async (db, user) =>
        {
            // A cursor beyond the last revision means that the database was restored from a backup.
            var reset = (request.DatasetId is { } id ? id != user.DatasetId : request.Cursor > 0)
                || request.Cursor > user.LastRevision;
            if (reset)
            {
                return new SyncResponse(user.DatasetId, true, 0, false, []);
            }

            var losers = await ApplyAsync(db, user, request.Changes, ct);
            await db.SaveChangesAsync(ct);

            // Entries accepted just now are echoed; leaving them out could make the cursor skip other ones.
            var rows = await db.Entries.AsNoTracking()
                .Where(e => e.UserId == user.UserId && e.Revision > request.Cursor)
                .OrderBy(e => e.Revision)
                .Take(SyncLimits.PageSize + 1)
                .ToListAsync(ct);

            var page = rows.Take(SyncLimits.PageSize).ToList();
            var cursor = page.Count > 0 ? page[^1].Revision : request.Cursor;
            var changes = page.Select(r => r.ToEntry()).ToList();
            var inPage = page.Select(r => r.Id).ToHashSet();
            changes.AddRange(losers.Where(e => !inPage.Contains(e.Id)));

            return new SyncResponse(user.DatasetId, false, cursor, rows.Count > SyncLimits.PageSize, changes);
        }, ct);

    /// <summary>
    /// Last write wins, except that a date outside <see cref="DateLimits"/> never does. Returns the server version of each
    /// rejected entry which differs from it.
    /// </summary>
    private async Task<List<TimeEntry>> ApplyAsync(
        TimekeeperDbContext db, UserRow user, IReadOnlyList<TimeEntry> changes, CancellationToken ct)
    {
        var ids = changes.Select(e => e.Id).ToList();
        var existing = await db.Entries
            .Where(e => e.UserId == user.UserId && ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var losers = new List<TimeEntry>();
        var outside = 0;
        foreach (var entry in changes)
        {
            existing.TryGetValue(entry.Id, out var row);

            // Rejecting the request instead would stop the sync of a device which still has such an entry from before the
            // limits, because it would send it again and again. A deletion does no harm and has to reach the other devices.
            var isOutside = !entry.IsDeleted && !DateLimits.Contains(entry.Date);
            if (isOutside)
            {
                outside++;
                if (row is null)
                {
                    continue;
                }
            }

            if (row is null)
            {
                row = new EntryRow { UserId = user.UserId, Id = entry.Id };
                db.Entries.Add(row);
            }
            else if (isOutside || entry.ModifiedAt.UtcTicks <= row.ModifiedAtTicks)
            {
                var current = row.ToEntry();
                if (!IsSame(current, entry))
                {
                    losers.Add(current);
                }

                continue;
            }

            row.Apply(entry, ++user.LastRevision);
        }

        if (outside > 0)
        {
            logger.LogWarning("{Count} synced changes were ignored, because their date is outside the allowed years.", outside);
        }

        return losers;
    }

    // Record equality compares instants only, but another offset is another content.
    private static bool IsSame(TimeEntry a, TimeEntry b) => a == b && a.Timestamp?.Offset == b.Timestamp?.Offset;
}
