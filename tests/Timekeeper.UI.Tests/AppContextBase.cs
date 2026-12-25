using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.UI.Platform;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>The app services with in-memory fakes. Now is Thursday, 2026-12-24 15:00, UTC as local zone, German.</summary>
public abstract class AppContextBase : BunitContext
{
    protected static readonly DateOnly Today = new(2026, 12, 24);

    private protected FakeStore Store { get; } = new();

    private protected FakeLinkStore Links { get; }

    private protected FakePlatform Platform { get; } = new();

    private protected FakeSyncLock SyncLock { get; } = new();

    private protected FakeBackend Backend { get; } = new();

    protected FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero));

    protected AppContextBase()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-CH");
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Links = new FakeLinkStore(Time);

        Services.AddLogging();
        Services.AddSingleton<TimeProvider>(Time);
        Services.AddSingleton<IEntryStore>(Store);
        Services.AddSingleton<ISettingsStore>(Store);
        Services.AddSingleton<ILinkStore>(Links);
        Services.AddSingleton<IPlatform>(Platform);
        Services.AddSingleton<ISyncLock>(SyncLock);
        Services.AddSingleton(new HttpClient(Backend) { BaseAddress = new Uri("https://time.example/") });
        Services.AddTimekeeperUi();
    }

    protected T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    protected void EnableSync() =>
        Store.Settings = Store.Settings with { Sync = new SyncSettings { Enabled = true, ApiKey = "test-key" } };

    protected async Task<TimeEntry> Seed(int hour, int minute = 0, DateOnly? date = null, bool inactive = false)
    {
        var entry = Get<EntryFactory>().NewTimestamp(date ?? Today, new TimeOnly(hour, minute), inactive: inactive);
        await Store.PutLocalAsync(entry);
        return entry;
    }

    /// <summary>Waits for the background sync which the next timer or call starts.</summary>
    protected async Task WaitForSync(Action start)
    {
        var sync = Get<SyncService>();
        var done = new TaskCompletionSource();
        void Check()
        {
            if (!sync.IsRunning)
            {
                done.TrySetResult();
            }
        }

        sync.StateChanged += Check;
        start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        sync.StateChanged -= Check;
    }
}
