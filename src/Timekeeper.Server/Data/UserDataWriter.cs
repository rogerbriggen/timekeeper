using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Timekeeper.Server.Data;

/// <summary>The single write path: one transaction per request, in which revisions are assigned.</summary>
public sealed class UserDataWriter(TimekeeperDbContext db)
{
    /// <summary>
    /// Runs the work while holding SQLite's write lock, then saves and commits. Revisions therefore become
    /// visible in the order in which they were assigned, and a reader can never skip one.
    /// </summary>
    public async Task<T> ExecuteAsync<T>(
        string userId, Func<TimekeeperDbContext, UserRow, Task<T>> work, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (SqliteConnection)db.Database.GetDbConnection();

        // Not deferred means BEGIN IMMEDIATE.
        await using var transaction = connection.BeginTransaction(deferred: false);
        await db.Database.UseTransactionAsync(transaction, ct);

        var user = await db.Users.SingleOrDefaultAsync(u => u.UserId == userId, ct);
        if (user is null)
        {
            user = new UserRow { UserId = userId, DatasetId = Guid.NewGuid() };
            db.Users.Add(user);
        }

        var result = await work(db, user);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}
