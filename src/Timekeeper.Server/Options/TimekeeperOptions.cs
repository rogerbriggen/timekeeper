namespace Timekeeper.Server.Options;

public sealed class TimekeeperOptions
{
    public const string Section = "Timekeeper";
    public const int MinApiKeyLength = 16;

    public string ApiKey { get; set; } = "";

    public string UserId { get; set; } = "default";

    public string TimeZone { get; set; } = "Europe/Zurich";

    /// <summary>Relative paths are resolved against the content root.</summary>
    public string DatabasePath { get; set; } = "data/timekeeper.db";

    public string[] AllowedOrigins { get; set; } = [];

    public EntraOptions Entra { get; set; } = new();
}
