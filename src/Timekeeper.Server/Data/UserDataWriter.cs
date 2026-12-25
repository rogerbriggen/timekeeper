using Microsoft.EntityFrameworkCore;

namespace Timekeeper.Server.Data;

/// <summary>The single write path: one transaction per request, in which revisions are assigned.</summary>
public sealed class UserDataWriter(TimekeeperDbContext db, IWriteTransactions transactions)
{
    /// <summary>
    /// Runs the work while holding the lock of the user, then saves and commits. Revisions therefore become
    /// visible in the order in which they were assigned, and a reader can never skip one.
    /// </summary>
    public async Task<T> ExecuteAsync<T>(
        string userId, Func<TimekeeperDbContext, UserRow, Task<T>> work, CancellationToken ct)
    {
        await using var transaction = await transactions.BeginAsync(db, userId, ct);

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
