using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Auth;

public sealed class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    /// <summary>Selects the configured key of the scheme. Without one the scheme accepts nothing.</summary>
    public Func<TimekeeperOptions, string?> Key { get; set; } = _ => null;
}

/// <summary>
/// Each key has its own scheme, so that a policy accepts only the keys which it names. All keys belong to the same user.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationOptions> schemeOptions,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<TimekeeperOptions> options)
    : AuthenticationHandler<ApiKeyAuthenticationOptions>(schemeOptions, logger, encoder)
{
    /// <summary>The key for everything, <see cref="TimekeeperOptions.ApiKey"/>.</summary>
    public const string SchemeName = "ApiKey";

    /// <summary>The key which can only add timestamps, <see cref="TimekeeperOptions.StampApiKey"/>.</summary>
    public const string StampSchemeName = "StampApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiRoutes.ApiKeyHeader, out var values))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var settings = options.Value;
        var sent = values.Count == 1 ? values[0] ?? "" : "";
        if (!Matches(sent, Options.Key(settings)))
        {
            // A policy can try several schemes, and each failure is logged. A key which belongs to another scheme is therefore
            // not a failure, otherwise every valid request would look like an attempt with a wrong key.
            var isKnown = Matches(sent, settings.ApiKey) || Matches(sent, settings.StampApiKey);
            return Task.FromResult(isKnown ? AuthenticateResult.NoResult() : AuthenticateResult.Fail("Invalid API key."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, settings.UserId)], Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    /// <summary>False without a configured key, whatever was sent.</summary>
    private static bool Matches(string sent, string? configured)
    {
        var expected = configured?.Trim();

        // Hashing first gives both sides the same length, so the comparison time reveals nothing.
        return !string.IsNullOrEmpty(expected) && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(sent)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
    }
}
