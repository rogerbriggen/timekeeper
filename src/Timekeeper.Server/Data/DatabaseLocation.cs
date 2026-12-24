using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Data;

public sealed class DatabaseLocation
{
    // Also the time a writer waits for the lock of another one.
    private const int BusyTimeoutSeconds = 30;

    public DatabaseLocation(IOptions<TimekeeperOptions> options, IHostEnvironment environment)
    {
        Path = System.IO.Path.GetFullPath(options.Value.DatabasePath, environment.ContentRootPath);
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            DefaultTimeout = BusyTimeoutSeconds,
        }.ToString();
    }

    public string Path { get; }

    public string ConnectionString { get; }
}
