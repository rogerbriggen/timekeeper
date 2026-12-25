using Microsoft.EntityFrameworkCore.Storage;

namespace Timekeeper.Server.Data;

/// <summary>The part of a write which depends on the database.</summary>
public interface IWriteTransactions
{
    /// <summary>
    /// Begins a transaction in which nobody else can read or write the row of this user through
    /// <see cref="UserDataWriter"/> until it ends, even if the row does not exist yet.
    /// </summary>
    /// <exception cref="DatabaseUnavailableException">The database cannot be reached at the moment.</exception>
    Task<IDbContextTransaction> BeginAsync(TimekeeperDbContext db, string userId, CancellationToken ct);
}

public sealed class DatabaseUnavailableException(Exception inner)
    : Exception("The database is not available.", inner);
