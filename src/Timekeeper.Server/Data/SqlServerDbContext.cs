using Microsoft.EntityFrameworkCore;

namespace Timekeeper.Server.Data;

/// <summary>The same model for SQL Server and Azure SQL.</summary>
public sealed class SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : TimekeeperDbContext(options)
{
    /// <summary>SQL Server limits the size of a key.</summary>
    public const int MaxUserIdLength = 128;

    // The default collation ignores the case, so that two user ids could mean the same user.
    private const string UserIdCollation = "Latin1_General_100_BIN2";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<UserRow>().Property(u => u.UserId).HasMaxLength(MaxUserIdLength).UseCollation(UserIdCollation);
        modelBuilder.Entity<EntryRow>().Property(e => e.UserId).HasMaxLength(MaxUserIdLength).UseCollation(UserIdCollation);
    }
}
