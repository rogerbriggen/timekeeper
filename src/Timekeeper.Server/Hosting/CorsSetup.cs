using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Hosting;

public static class CorsSetup
{
    /// <summary>For a PWA which is hosted on another origin. Without configured origins nothing is allowed.</summary>
    public const string Policy = "TimekeeperApp";

    public static IServiceCollection AddTimekeeperCors(this IServiceCollection services)
    {
        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<TimekeeperOptions>>((cors, options) =>
            cors.AddPolicy(Policy, policy => policy
                .WithOrigins([.. options.Value.AllowedOrigins.Select(o => o.Trim().TrimEnd('/'))])
                .WithMethods(HttpMethods.Post)
                .WithHeaders("Content-Type", ApiRoutes.ApiKeyHeader)));
        return services;
    }
}
