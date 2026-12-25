using Microsoft.EntityFrameworkCore;
using Timekeeper.Core.Model;

namespace Timekeeper.Server.Data;

/// <summary>The context for SQLite and the base for other databases, which need their own type for their own migrations.</summary>
public class TimekeeperDbContext : DbContext
{
    public TimekeeperDbContext(DbContextOptions<TimekeeperDbContext> options)
        : base(options)
    {
    }

    protected TimekeeperDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<UserRow> Users => Set<UserRow>();

    public DbSet<EntryRow> Entries => Set<EntryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserRow>(user =>
        {
            user.ToTable("Users");
            user.HasKey(u => u.UserId);
        });

        modelBuilder.Entity<EntryRow>(entry =>
        {
            entry.ToTable("Entries");
            entry.HasKey(e => new { e.UserId, e.Id });
            entry.HasIndex(e => new { e.UserId, e.Revision }).IsUnique();
            entry.Property(e => e.Note).HasMaxLength(TimeEntry.MaxNoteLength);
        });
    }
}
