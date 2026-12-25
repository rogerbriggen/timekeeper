using System.Security.Claims;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Auth;

public static class AuthSetup
{
    /// <summary>For the app: API key, or the session of a signed-in user if Entra is configured.</summary>
    public const string ApiPolicy = "TimekeeperApi";

    /// <summary>
    /// For automations: API key, or the key which can only add timestamps. Without cookies there is no way to call it from a
    /// foreign web page.
    /// </summary>
    public const string ApiKeyPolicy = "TimekeeperApiKey";

    public static IServiceCollection AddTimekeeperAuth(this IServiceCollection services, IConfiguration configuration)
    {
        List<string> apiSchemes = [ApiKeyAuthenticationHandler.SchemeName];
        var authentication = services.AddAuthentication()
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationHandler.SchemeName, scheme => scheme.Key = settings => settings.ApiKey)
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationHandler.StampSchemeName, scheme => scheme.Key = settings => settings.StampApiKey);

        // Read here already, because the handler must not exist without its settings.
        var entra = configuration.GetSection(EntraOptions.Section).Get<EntraOptions>() ?? new EntraOptions();
        if (entra.IsEnabled)
        {
            authentication.AddEntraSignIn(entra);
            apiSchemes.Add(EntraSignIn.SessionScheme);
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(ApiPolicy, policy => policy
                .AddAuthenticationSchemes([.. apiSchemes])
                .RequireAuthenticatedUser()
                .RequireClaim(ClaimTypes.NameIdentifier))
            .AddPolicy(ApiKeyPolicy, policy => policy
                .AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName, ApiKeyAuthenticationHandler.StampSchemeName)
                .RequireAuthenticatedUser()
                .RequireClaim(ClaimTypes.NameIdentifier));
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        return services;
    }
}
