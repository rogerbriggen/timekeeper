using Microsoft.Extensions.Options;

namespace Timekeeper.Server.Options;

public sealed class TimekeeperOptionsValidator : IValidateOptions<TimekeeperOptions>
{
    public ValidateOptionsResult Validate(string? name, TimekeeperOptions options)
    {
        var errors = new List<string>();
        var key = options.ApiKey?.Trim() ?? "";

        // Messages must never contain the key.
        if (key.Length > 0 && key.Length < TimekeeperOptions.MinApiKeyLength)
        {
            errors.Add($"Timekeeper:ApiKey must have at least {TimekeeperOptions.MinApiKeyLength} characters.");
        }

        if (key.Any(c => c is < ' ' or > '~'))
        {
            errors.Add("Timekeeper:ApiKey may only contain printable ASCII characters.");
        }

        if (string.IsNullOrWhiteSpace(options.UserId))
        {
            errors.Add("Timekeeper:UserId must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(options.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _))
        {
            errors.Add($"Timekeeper:TimeZone '{options.TimeZone}' is not a known time zone.");
        }

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            errors.Add("Timekeeper:DatabasePath must not be empty.");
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
}
