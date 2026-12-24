using Microsoft.EntityFrameworkCore;

namespace Timekeeper.Server.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddTimekeeperDatabase(this IServiceCollection services)
    {
        services.AddSingleton<DatabaseLocation>();
        services.AddDbContext<TimekeeperDbContext>((provider, db) =>
            db.UseSqlite(provider.GetRequiredService<DatabaseLocation>().ConnectionString));
        services.AddScoped<UserDataWriter>();
        return services;
    }

    public static async Task MigrateDatabaseAsync(this WebApplication app)
    {
        var location = app.Services.GetRequiredService<DatabaseLocation>();
        Directory.CreateDirectory(Path.GetDirectoryName(location.Path)!);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TimekeeperDbContext>();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    }
}
