using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Timekeeper.Server.Data;

/// <summary>SQLite has only one write lock for the whole file. It is taken right at the beginning.</summary>
public sealed class SqliteWriteTransactions : IWriteTransactions
{
    public async Task<IDbContextTransaction> BeginAsync(TimekeeperDbContext db, string userId, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (SqliteConnection)db.Database.GetDbConnection();

        // Not deferred means BEGIN IMMEDIATE.
        return (await db.Database.UseTransactionAsync(connection.BeginTransaction(deferred: false), ct))!;
    }
}
