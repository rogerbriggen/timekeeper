using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Timekeeper.Server.Auth;

public static class AuthSetup
{
    public const string ApiPolicy = "TimekeeperApi";

    // Another scheme (for example JwtBearer for Entra) is registered below and added to this list.
    private static readonly string[] ApiSchemes = [ApiKeyAuthenticationHandler.SchemeName];

    public static IServiceCollection AddTimekeeperAuth(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(ApiPolicy, policy => policy
                .AddAuthenticationSchemes(ApiSchemes)
                .RequireAuthenticatedUser()
                .RequireClaim(ClaimTypes.NameIdentifier));
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        return services;
    }
}
