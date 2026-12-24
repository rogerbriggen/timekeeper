using Microsoft.Extensions.Options;

namespace Timekeeper.Server.Options;

public static class OptionsSetup
{
    public static IServiceCollection AddTimekeeperOptions(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<TimekeeperOptions>, TimekeeperOptionsValidator>();
        services.AddOptions<TimekeeperOptions>()
            .BindConfiguration(TimekeeperOptions.Section)
            .ValidateOnStart();
        return services;
    }
}
