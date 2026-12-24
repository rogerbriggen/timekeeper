using Microsoft.EntityFrameworkCore;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Data;

namespace Timekeeper.Server.Sync;

public sealed class SyncService(UserDataWriter writer)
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

    /// <summary>Last write wins. Returns the server version of each rejected entry which differs from it.</summary>
    private static async Task<List<TimeEntry>> ApplyAsync(
        TimekeeperDbContext db, UserRow user, IReadOnlyList<TimeEntry> changes, CancellationToken ct)
    {
        var ids = changes.Select(e => e.Id).ToList();
        var existing = await db.Entries
            .Where(e => e.UserId == user.UserId && ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var losers = new List<TimeEntry>();
        foreach (var entry in changes)
        {
            if (!existing.TryGetValue(entry.Id, out var row))
            {
                row = new EntryRow { UserId = user.UserId, Id = entry.Id };
                db.Entries.Add(row);
            }
            else if (entry.ModifiedAt.UtcTicks <= row.ModifiedAtTicks)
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

        return losers;
    }

    // Record equality compares instants only, but another offset is another content.
    private static bool IsSame(TimeEntry a, TimeEntry b) => a == b && a.Timestamp?.Offset == b.Timestamp?.Offset;
}
