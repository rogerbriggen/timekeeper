using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddTimekeeperDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<UserDataWriter>();

        // The services depend on the choice, so it is needed before the options are available.
        var kind = configuration.GetValue($"{TimekeeperOptions.Section}:{nameof(TimekeeperOptions.Database)}", DatabaseKind.Sqlite);
        if (kind == DatabaseKind.SqlServer)
        {
            services.AddDbContext<TimekeeperDbContext, SqlServerDbContext>((provider, db) =>
                db.UseSqlServer(provider.GetRequiredService<IOptions<TimekeeperOptions>>().Value.SqlServerConnectionString));
            services.AddSingleton<IWriteTransactions, SqlServerWriteTransactions>();
        }
        else
        {
            services.AddSingleton<DatabaseLocation>();
            services.AddDbContext<TimekeeperDbContext>((provider, db) =>
                db.UseSqlite(provider.GetRequiredService<DatabaseLocation>().ConnectionString));
            services.AddSingleton<IWriteTransactions, SqliteWriteTransactions>();
        }

        return services;
    }

    /// <summary>Prepares the SQLite file. SQL Server is prepared by <see cref="SqlServerWriteTransactions"/> when it is first used.</summary>
    public static async Task MigrateDatabaseAsync(this WebApplication app)
    {
        if (app.Services.GetService<DatabaseLocation>() is not { } location)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(location.Path)!);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TimekeeperDbContext>();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    }

    /// <summary>Answers with 503 while the database cannot be reached, so that clients know that they should try again.</summary>
    public static void UseDatabaseUnavailableResponse(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (DatabaseUnavailableException e) when (!context.Response.HasStarted)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseSetup))
                    .LogError(e.InnerException, "The database is not available.");
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "60";
            }
        });
}
