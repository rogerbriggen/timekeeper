using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Timekeeper.Server.Data;

namespace Timekeeper.Server.Options;

public sealed class TimekeeperOptionsValidator : IValidateOptions<TimekeeperOptions>
{
    public ValidateOptionsResult Validate(string? name, TimekeeperOptions options)
    {
        var errors = new List<string>();
        var key = options.ApiKey?.Trim() ?? "";
        var stampKey = options.StampApiKey?.Trim() ?? "";
        ValidateKey(nameof(TimekeeperOptions.ApiKey), key, errors);
        ValidateKey(nameof(TimekeeperOptions.StampApiKey), stampKey, errors);

        // Otherwise the key in an automation would give access to everything, although it seems to be restricted.
        if (stampKey.Length > 0 && stampKey == key)
        {
            errors.Add("Timekeeper:StampApiKey must differ from Timekeeper:ApiKey.");
        }

        if (string.IsNullOrWhiteSpace(options.UserId))
        {
            errors.Add("Timekeeper:UserId must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(options.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _))
        {
            errors.Add($"Timekeeper:TimeZone '{options.TimeZone}' is not a known time zone.");
        }

        if (options.Database == DatabaseKind.SqlServer)
        {
            ValidateSqlServer(options, errors);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(options.DatabasePath))
            {
                errors.Add("Timekeeper:DatabasePath must not be empty.");
            }

            // Otherwise the data would silently go to a file.
            if (!string.IsNullOrWhiteSpace(options.SqlServerConnectionString))
            {
                errors.Add("Timekeeper:SqlServerConnectionString is only used if Timekeeper:Database is SqlServer.");
            }
        }

        if (options.Entra.IsEnabled)
        {
            // Half a configuration must not look like a working one, and "common" would admit every tenant.
            foreach (var (setting, value) in new[]
            {
                (nameof(EntraOptions.TenantId), options.Entra.TenantId),
                (nameof(EntraOptions.ClientId), options.Entra.ClientId),
                (nameof(EntraOptions.UserObjectId), options.Entra.UserObjectId),
            })
            {
                if (!Guid.TryParseExact(value?.Trim(), "D", out _))
                {
                    errors.Add($"{EntraOptions.Section}:{setting} must be a GUID. Leave all Entra settings empty to turn it off.");
                }
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    // Messages must never contain the key.
    private static void ValidateKey(string setting, string key, List<string> errors)
    {
        if (key.Length > 0 && key.Length < TimekeeperOptions.MinApiKeyLength)
        {
            errors.Add($"{TimekeeperOptions.Section}:{setting} must have at least {TimekeeperOptions.MinApiKeyLength} characters.");
        }

        if (key.Any(c => c is < ' ' or > '~'))
        {
            errors.Add($"{TimekeeperOptions.Section}:{setting} may only contain printable ASCII characters.");
        }
    }

    private static void ValidateSqlServer(TimekeeperOptions options, List<string> errors)
    {
        // Messages must never contain the connection string, it may have a password.
        try
        {
            var connection = new SqlConnectionStringBuilder(options.SqlServerConnectionString);
            if (string.IsNullOrWhiteSpace(connection.DataSource) || string.IsNullOrWhiteSpace(connection.InitialCatalog))
            {
                errors.Add("Timekeeper:SqlServerConnectionString must name the server and the database.");
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException)
        {
            errors.Add("Timekeeper:SqlServerConnectionString is not a valid connection string.");
        }

        if (options.UserId?.Length > SqlServerDbContext.MaxUserIdLength)
        {
            errors.Add($"Timekeeper:UserId must not be longer than {SqlServerDbContext.MaxUserIdLength} characters.");
        }

        // There is no file next to which they could be stored, and temporary keys would end the sessions with every restart.
        if (options.Entra.IsEnabled && string.IsNullOrWhiteSpace(options.KeysPath))
        {
            errors.Add("Timekeeper:KeysPath must be set if Entra is used with SQL Server.");
        }
    }
}
