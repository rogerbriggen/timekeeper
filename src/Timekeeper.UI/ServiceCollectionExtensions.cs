using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Services;

namespace Timekeeper.UI;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// The host additionally registers <c>IEntryStore</c>, <c>ISettingsStore</c>, <c>ILinkStore</c>, <c>IPlatform</c>, <c>ISyncLock</c>
    /// and <c>HttpClient</c>.
    /// </summary>
    public static IServiceCollection AddTimekeeperUi(this IServiceCollection services)
    {
        services.AddLocalization();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<EntryFactory>();
        services.TryAddSingleton<WorkCalculator>();
        services.TryAddSingleton<ISyncAuthenticator, SyncAuthenticator>();
        services.TryAddScoped<SyncClient>();

        services.TryAddScoped<SettingsService>();
        services.TryAddScoped<SyncService>();
        services.TryAddScoped<AccountService>();
        services.TryAddScoped<EntryService>();
        services.TryAddScoped<LinkLimiter>();
        services.TryAddScoped<ExportService>();
        services.TryAddScoped<ToastService>();
        return services;
    }
}
