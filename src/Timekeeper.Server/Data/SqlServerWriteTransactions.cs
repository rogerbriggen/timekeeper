using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Timekeeper.Server.Data;

/// <summary>
/// Locks the row of the user. The database is only used here, so only after the caller was authenticated: a free or
/// serverless Azure SQL database pauses itself, and every connection wakes it up and costs compute time. The tables are
/// therefore created by the first write and not when the server starts.
/// </summary>
public sealed class SqlServerWriteTransactions : IWriteTransactions, IDisposable
{
    // Together more than a minute, which is the time a paused database needs to resume.
    private const int MaxRetries = 16;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(5);

    // In addition to those which EF Core knows. In this order: the database is paused, a timeout while connecting, and
    // "cannot open database".
    private static readonly int[] TransientErrors = [40613, -2, 4060];

    private readonly SemaphoreSlim _migration = new(1, 1);
    private volatile bool _isMigrated;

    public async Task<IDbContextTransaction> BeginAsync(TimekeeperDbContext db, string userId, CancellationToken ct)
    {
        await OpenAsync(db, ct);
        await MigrateAsync(db, ct);

        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // UPDLOCK lets only one transaction in. HOLDLOCK keeps the lock until the end and, if there is no such row yet,
        // locks the gap in which it would be.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM Users WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId}", ct);
        return transaction;
    }

    public void Dispose() => _migration.Dispose();

    // Only opening is repeated, because after that it could be unknown whether something was already saved.
    private static async Task OpenAsync(TimekeeperDbContext db, CancellationToken ct)
    {
        var retry = new SqlServerRetryingExecutionStrategy(db, MaxRetries, MaxRetryDelay, TransientErrors);
        try
        {
            await retry.ExecuteAsync(token => db.Database.OpenConnectionAsync(token), ct);
        }
        catch (Exception e) when (e is SqlException or RetryLimitExceededException && !ct.IsCancellationRequested)
        {
            throw new DatabaseUnavailableException(e);
        }
    }

    private async Task MigrateAsync(TimekeeperDbContext db, CancellationToken ct)
    {
        if (_isMigrated)
        {
            return;
        }

        await _migration.WaitAsync(ct);
        try
        {
            if (!_isMigrated)
            {
                await db.Database.MigrateAsync(ct);
                _isMigrated = true;
            }
        }
        finally
        {
            _migration.Release();
        }
    }
}
