using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class TabCoordinationTests : AppContextBase
{
    private SyncService OtherTab() => new(
        new SyncClient(Get<HttpClient>(), Store, Get<ISyncAuthenticator>()),
        new SettingsService(Store),
        Platform,
        SyncLock,
        Time,
        NullLogger<SyncService>.Instance);

    [Fact]
    public async Task Only_one_tab_syncs_at_a_time()
    {
        var release = new TaskCompletionSource();
        using var slow = new SlowBackend(Backend, release.Task);
        using var http = new HttpClient(slow) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        using var other = OtherTab();

        var first = Get<SyncService>().SyncNowAsync();
        var second = other.SyncNowAsync();
        await WaitUntil(() => Backend.Requests == 1 && other.IsRunning);

        // Enough for the second request, if it did not wait.
        await Task.Delay(50);
        Assert.False(second.IsCompleted);
        Assert.Equal(1, Backend.Requests);

        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, Backend.Requests);
        Assert.Equal(SyncStatus.Success, other.LastResult!.Status);
        Assert.False(SyncLock.IsHeld);
    }

    [Fact]
    public async Task The_settings_are_read_after_waiting_for_the_other_tab()
    {
        EnableSync();
        await Seed(8);
        await Get<SettingsService>().GetAsync();
        var held = await SyncLock.AcquireAsync();
        var sync = Get<SyncService>();

        var run = sync.SyncNowAsync();
        await WaitUntil(() => sync.IsRunning);
        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        await held.DisposeAsync();
        await run;

        Assert.Equal(0, Backend.Requests);
        Assert.Equal(SyncStatus.NotConfigured, sync.LastResult!.Status);
        Assert.False(sync.IsRunning);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_next_tab_can_sync_after_a_run_which_failed_or_had_nothing_to_do(bool fails)
    {
        Store.Fails = fails;
        if (fails)
        {
            EnableSync();
        }

        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(fails, Get<SyncService>().HasFailed);
        Assert.False(SyncLock.IsHeld);
    }

    [Fact]
    public async Task A_change_is_repeated_on_what_another_tab_has_just_saved()
    {
        var service = Get<SettingsService>();
        SaveInAnotherTabBeforeTheNextOne(s => s with { Language = "de" });

        var updated = await service.UpdateAsync(s => s with { Work = s.Work with { WorkdayMinutes = 504 } });

        Assert.Equal("de", Store.Settings.Language);
        Assert.Equal(504, Store.Settings.Work.WorkdayMinutes);
        Assert.Same(Store.Settings, updated);
        Assert.Same(Store.Settings, await service.GetAsync());
    }

    [Fact]
    public void A_returning_sign_in_does_not_undo_a_server_changed_at_the_same_moment()
    {
        var attempt = Guid.NewGuid();
        var changed = new SyncSettings { ServerUrl = "https://sync.example", ApiKey = "other-key" };
        Store.Settings = Store.Settings with { Sync = new SyncSettings { ApiKey = "test-key", SignInAttempt = attempt } };
        Backend.Session = new SessionInfo(true, true, "Test User");
        SaveInAnotherTabBeforeTheNextOne(s => s with { Sync = changed });

        Get<NavigationManager>().NavigateTo($"settings?signin=ok&attempt={attempt}");
        var page = Render<SettingsPage>();

        page.WaitForElement("[role=alert]");
        Assert.Equal(changed, Store.Settings.Sync);
    }

    [Fact]
    public async Task A_sign_in_does_not_start_if_the_server_is_changed_at_the_same_moment()
    {
        var changed = new SyncSettings { ServerUrl = "https://sync.example", ApiKey = "other-key" };
        SaveInAnotherTabBeforeTheNextOne(s => s with { Sync = changed });

        Assert.False(await Get<AccountService>().SignInAsync());

        Assert.Equal(changed, Store.Settings.Sync);
        Assert.DoesNotContain(ApiRoutes.SignIn, Get<NavigationManager>().Uri);
    }

    private void SaveInAnotherTabBeforeTheNextOne(Func<AppSettings, AppSettings> change) => Store.BeforeSettingsSaved = () =>
    {
        Store.BeforeSettingsSaved = null;
        Store.Settings = change(Store.Settings);
    };

    private sealed class SlowBackend(HttpMessageHandler inner, Task release) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            await release;
            return response;
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
