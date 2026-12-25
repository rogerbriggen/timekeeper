using System.Globalization;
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
        using var slow = new SlowBackend(Backend);
        using var http = new HttpClient(slow) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        using var other = OtherTab();

        var first = Get<SyncService>().SyncNowAsync();
        var second = other.SyncNowAsync();
        await SyncLock.Blocked;
        await slow.Requested;
        Assert.Equal(1, Backend.Requests);

        slow.Release();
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
        await SyncLock.Blocked;
        Assert.True(sync.IsRunning);
        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        await held.DisposeAsync();
        await run;

        Assert.Equal(0, Backend.Requests);
        Assert.Equal(SyncStatus.NotConfigured, sync.LastResult!.Status);
        Assert.False(sync.IsRunning);
    }

    [Fact]
    public async Task After_a_sync_of_another_tab_nothing_more_goes_to_the_previous_server()
    {
        using var backend = new InterruptedBackend(Backend, async number =>
        {
            if (number == 1)
            {
                Store.Settings = Store.Settings with
                {
                    Sync = new SyncSettings { Enabled = true, ServerUrl = "https://sync.example", ApiKey = "other-key" },
                };
                await Store.ResetSyncAsync(Store.State, new SyncState(Guid.NewGuid(), 0));
            }
        });
        using var http = new HttpClient(backend) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        await Seed(8);

        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(("time.example", "test-key"), backend.Requests[0]);
        Assert.NotEmpty(backend.Requests[1..]);
        Assert.All(backend.Requests[1..], r => Assert.Equal(("sync.example", "other-key"), r));
    }

    [Fact]
    public async Task Nothing_goes_to_a_server_which_another_tab_has_just_replaced()
    {
        using var backend = new InterruptedBackend(Backend, _ => Task.CompletedTask);
        using var http = new HttpClient(backend) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        await Seed(8);
        Store.BeforeDirtyRead = () => Store.Settings = Store.Settings with
        {
            Sync = new SyncSettings { Enabled = true, ServerUrl = "https://sync.example", ApiKey = "other-key" },
        };

        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(("sync.example", "other-key"), Assert.Single(backend.Requests));
        Assert.Equal(SyncStatus.Success, Get<SyncService>().LastResult!.Status);
    }

    [Fact]
    public async Task A_run_which_never_gets_its_turn_ends()
    {
        TimeEntry? received = null;
        using var backend = new InterruptedBackend(Backend, number =>
        {
            // The first run without an interruption provides the id of the data set.
            if (number > 1)
            {
                Backend.Changes.Add(received!);
                Store.ResetSyncAsync(Store.State, Store.State! with { Cursor = Backend.Changes.Count });
            }

            return Task.CompletedTask;
        });
        using var http = new HttpClient(backend) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        received = await Seed(8);
        await Get<SyncService>().SyncNowAsync();
        Assert.Equal(SyncStatus.Success, Get<SyncService>().LastResult!.Status);

        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(1 + 3, backend.Requests.Count);
        Assert.Equal(SyncStatus.Busy, Get<SyncService>().LastResult!.Status);
        Assert.False(SyncLock.IsHeld);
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
    public void A_workday_which_is_selected_in_two_tabs_at_the_same_moment_stays_selected()
    {
        var page = Render<SettingsPage>();
        SaveInAnotherTabBeforeTheNextOne(s => s with
        {
            Work = s.Work with { Workdays = [.. s.Work.Workdays, DayOfWeek.Saturday, DayOfWeek.Sunday] },
        });

        var saturday = CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(DayOfWeek.Saturday);
        page.Find($"button[aria-label='{saturday}']").Click();

        page.WaitForAssertion(() => Assert.Equal(7, Store.Settings.Work.Workdays.Count));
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

    /// <summary>Delays each answer until the test releases it.</summary>
    private sealed class SlowBackend(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Requested => _requested.Task.WaitAsync(TimeSpan.FromSeconds(10));

        public void Release() => _release.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            _requested.TrySetResult();
            await _release.Task;
            return response;
        }
    }

    /// <summary>Another tab without the lock does something before the answer arrives.</summary>
    private sealed class InterruptedBackend(HttpMessageHandler inner, Func<int, Task> otherTab) : DelegatingHandler(inner)
    {
        public List<(string Host, string Key)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.Host, request.Headers.GetValues(ApiRoutes.ApiKeyHeader).Single()));
            var response = await base.SendAsync(request, cancellationToken);
            await otherTab(Requests.Count);
            return response;
        }
    }
}
