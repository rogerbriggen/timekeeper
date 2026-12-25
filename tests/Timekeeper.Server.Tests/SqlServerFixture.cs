using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Timekeeper.Server.Tests;

/// <summary>One SQL Server in a container for all tests of the collection. Without Docker these tests are skipped.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private const string Login = "timekeeper";
    private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
    private MsSqlContainer? _container;
    private string? _unavailable;
    private SqlServerTestDatabase? _shared;

    public async Task InitializeAsync()
    {
        try
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException e) when (Environment.GetEnvironmentVariable("CI") is null)
        {
            // In a CI build a missing Docker must be noticed, there the exception fails the tests.
            _unavailable = $"Docker is not available: {e.Message}";
            return;
        }

        Execute("master", $"CREATE LOGIN {Login} WITH PASSWORD = '{_password}'");
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>The same database for each test, without the rows of the previous one. That is much faster than a new one.</summary>
    internal SqlServerTestDatabase EmptyDatabase()
    {
        _shared ??= CreateDatabase();
        _shared.Execute("IF OBJECT_ID('Users') IS NOT NULL BEGIN DELETE FROM Entries; DELETE FROM Users END");
        return _shared;
    }

    /// <summary>A new database without tables.</summary>
    internal SqlServerTestDatabase CreateDatabase()
    {
        Skip.If(_unavailable is not null, _unavailable);

        // Row versioning is the default of Azure SQL, but not of SQL Server. The roles are those in docs/Azure.md.
        var name = $"timekeeper-{Guid.NewGuid():N}";
        Execute("master", $"CREATE DATABASE [{name}]");
        Execute("master", $"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON");
        Execute(name, $"""
            CREATE USER {Login} FOR LOGIN {Login};
            ALTER ROLE db_datareader ADD MEMBER {Login};
            ALTER ROLE db_datawriter ADD MEMBER {Login};
            ALTER ROLE db_ddladmin ADD MEMBER {Login};
            """);
        return new SqlServerTestDatabase(this, name);
    }

    internal string ConnectionString(string database) => new SqlConnectionStringBuilder(_container!.GetConnectionString())
    {
        InitialCatalog = database,
        UserID = Login,
        Password = _password,
        PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock,
    }.ToString();

    internal object? Execute(string database, string sql)
    {
        var settings = new SqlConnectionStringBuilder(_container!.GetConnectionString()) { InitialCatalog = database, Pooling = false };
        using var connection = new SqlConnection(settings.ToString());
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return command.ExecuteScalar();
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}

/// <summary>A database which the server uses with the least possible rights. It disappears together with the container.</summary>
internal sealed class SqlServerTestDatabase(SqlServerFixture server, string name) : ITestDatabase
{
    public Dictionary<string, string> Settings { get; } = new()
    {
        ["Timekeeper:Database"] = "SqlServer",
        ["Timekeeper:SqlServerConnectionString"] = server.ConnectionString(name),
    };

    IEnumerable<KeyValuePair<string, string>> ITestDatabase.Settings => Settings;

    public object? Execute(string sql) => server.Execute(name, sql);

    public void SetOnline(bool online) => server.Execute(
        "master", $"ALTER DATABASE [{name}] SET {(online ? "ONLINE" : "OFFLINE WITH ROLLBACK IMMEDIATE")}");

    public void Dispose()
    {
    }
}
