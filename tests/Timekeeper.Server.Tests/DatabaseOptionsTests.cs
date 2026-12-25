using Microsoft.Data.SqlClient;

namespace Timekeeper.Server.Tests;

public sealed class DatabaseOptionsTests
{
    private const string Valid = "Server=sql.example;Database=timekeeper;Password=secret-value";

    private sealed class Configuration(params (string Name, string Value)[] settings) : ITestDatabase
    {
        public IEnumerable<KeyValuePair<string, string>> Settings =>
            settings.Select(s => KeyValuePair.Create($"Timekeeper:{s.Name}", s.Value));

        public void Dispose()
        {
        }
    }

    [Theory]
    [InlineData("SqlServer", "", "Timekeeper:SqlServerConnectionString")]
    [InlineData("SqlServer", "Server=sql.example;Password=secret-value", "Timekeeper:SqlServerConnectionString")]
    [InlineData("SqlServer", "secret-value", "Timekeeper:SqlServerConnectionString")]
    [InlineData("SqlServer", "Server=sql.example;Database=timekeeper;Encrypt=secret-value", "Timekeeper:SqlServerConnectionString")]
    [InlineData("Sqlite", Valid, "Timekeeper:SqlServerConnectionString")]
    [InlineData("Oracle", "", "Timekeeper:Database")]
    public async Task AnInvalidDatabaseStopsTheStart(string database, string connection, string expected)
    {
        await using var server = new TestServer(
            new Configuration(("Database", database), ("SqlServerConnectionString", connection)));

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient());

        Assert.Contains(expected, error.ToString());
        Assert.DoesNotContain("secret-value", error.ToString());
    }

    [Fact]
    public void TheDriverSupportsManagedIdentities()
    {
        // This depends only on a package which no code refers to.
        Assert.NotNull(SqlAuthenticationProvider.GetProvider(SqlAuthenticationMethod.ActiveDirectoryManagedIdentity));
    }

    [Fact]
    public async Task TheUserIdMustFitIntoTheKey()
    {
        await using var server = new TestServer(
            new Configuration(("Database", "SqlServer"), ("SqlServerConnectionString", Valid)), userId: new string('x', 129));

        Assert.Contains("Timekeeper:UserId", Assert.ThrowsAny<Exception>(() => server.CreateClient()).ToString());
    }

    [Fact]
    public async Task WithoutAReachableDatabaseTheServerStartsAndEntraNeedsAFolderForItsKeys()
    {
        var folder = Directory.CreateTempSubdirectory("timekeeper-test-");
        try
        {
            (string, string)[] settings = [("Database", "SqlServer"), ("SqlServerConnectionString", Valid)];
            await using var incomplete = new TestServer(new Configuration(settings), entra: new FakeEntra());
            Assert.Contains("Timekeeper:KeysPath", Assert.ThrowsAny<Exception>(() => incomplete.CreateClient()).ToString());

            var keys = Path.Combine(folder.FullName, "keys");
            var entra = new FakeEntra();
            await using var server = new TestServer(new Configuration([.. settings, ("KeysPath", keys)]), entra: entra);
            using var browser = new Browser(server);
            await browser.SignInAsync(nonce => entra.Token(nonce));
            Assert.Single(Directory.GetFiles(keys, "key-*.xml"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
