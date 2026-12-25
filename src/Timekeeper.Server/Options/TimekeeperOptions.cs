namespace Timekeeper.Server.Options;

public enum DatabaseKind
{
    Sqlite,
    SqlServer,
}

public sealed class TimekeeperOptions
{
    public const string Section = "Timekeeper";
    public const int MinApiKeyLength = 16;

    /// <summary>Key for the whole API.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Optional key which can only add timestamps, for automations such as iPhone Shortcuts.</summary>
    public string StampApiKey { get; set; } = "";

    public string UserId { get; set; } = "default";

    public string TimeZone { get; set; } = "Europe/Zurich";

    public DatabaseKind Database { get; set; } = DatabaseKind.Sqlite;

    /// <summary>The SQLite file. Relative paths are resolved against the content root.</summary>
    public string DatabasePath { get; set; } = "data/timekeeper.db";

    /// <summary>Only for <see cref="DatabaseKind.SqlServer"/>. The database must exist, the server creates only the tables.</summary>
    public string SqlServerConnectionString { get; set; } = "";

    /// <summary>
    /// Folder for the keys which protect the sessions of <see cref="Entra"/>. If empty, the folder "keys" next to the SQLite
    /// file. Relative paths are resolved against the content root.
    /// </summary>
    public string KeysPath { get; set; } = "";

    public string[] AllowedOrigins { get; set; } = [];

    public EntraOptions Entra { get; set; } = new();
}
