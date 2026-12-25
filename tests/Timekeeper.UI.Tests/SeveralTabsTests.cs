using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>Another tab shares the store, but not the services. Its changes are therefore made directly in the store.</summary>
public sealed class SeveralTabsTests : AppContextBase
{
    private static readonly DayOfWeek[] Weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];

    [Fact]
    public async Task A_sync_turned_off_in_another_tab_sends_nothing_any_more()
    {
        EnableSync();
        var sync = Get<SyncService>();
        await WaitForSync(sync.Start);
        Assert.Equal(1, Backend.Requests);

        SaveInAnotherTab(s => s with { Sync = s.Sync with { Enabled = false } });
        await Seed(8);
        await WaitForSync(Platform.Resume);

        Assert.Equal(1, Backend.Requests);
        Assert.Equal(SyncStatus.NotConfigured, sync.LastResult!.Status);
    }

    [Fact]
    public async Task The_sync_uses_the_server_and_the_key_from_another_tab()
    {
        using var recorder = new RequestRecorder(Backend);
        using var http = new HttpClient(recorder) { BaseAddress = new Uri("https://time.example/") };
        Services.AddSingleton(http);
        EnableSync();
        var sync = Get<SyncService>();
        await sync.SyncNowAsync();

        SaveInAnotherTab(s => s with { Sync = s.Sync with { ServerUrl = "https://sync.example", ApiKey = "other-key" } });
        await sync.SyncNowAsync();

        Assert.Equal([("time.example", "test-key"), ("sync.example", "other-key")], recorder.Requests);
    }

    [Fact]
    public async Task Only_a_real_difference_is_reported()
    {
        var service = Get<SettingsService>();
        var reports = 0;
        service.Changed += () => reports++;
        await service.ReloadAsync();
        Assert.Equal(0, reports);

        // Loading creates new objects each time, also if nothing has changed.
        SaveInAnotherTab(s => s with { Work = s.Work with { Workdays = [.. s.Work.Workdays] } });
        await service.ReloadAsync();
        Assert.Equal(0, reports);

        SaveInAnotherTab(s => s with { Work = s.Work with { Workdays = Weekend } });
        await service.ReloadAsync();
        await service.ReloadAsync();
        Assert.Equal(1, reports);
        Assert.Equal(Weekend, (await service.GetAsync()).Work.Workdays);
    }

    [Fact]
    public async Task A_slow_reload_does_not_bring_back_the_settings_from_before_a_change()
    {
        var store = new BlockingStore();
        var service = new SettingsService(store);

        var reload = service.ReloadAsync();
        var update = service.UpdateAsync(s => s with { Language = "de" });
        store.FirstLoad.SetResult();
        await Task.WhenAll(reload, update);

        Assert.Equal("de", (await service.GetAsync()).Language);
    }

    [Fact]
    public async Task The_settings_page_shows_changes_from_another_tab()
    {
        EnableSync();
        var page = OpenSettings();

        SaveInAnotherTab(s => s with
        {
            Work = s.Work with { WorkdayMinutes = 504 },
            Sync = s.Sync with { Enabled = false, ServerUrl = "https://sync.example", ApiKey = null },
        });
        await WaitForSync(() => _ = Get<SyncService>().SyncNowAsync());

        page.WaitForAssertion(() =>
        {
            Assert.Equal("8:24", page.Find("input[name=workday]").GetAttribute("value"));
            Assert.Equal("https://sync.example", page.Find("input[name=server]").GetAttribute("value"));
            Assert.False(page.Find("input[name=sync-enabled]").HasAttribute("checked"));
            Assert.True(string.IsNullOrEmpty(page.Find("input[name=api-key]").GetAttribute("value")));
        });
    }

    [Theory]
    [InlineData("https://sync.example", true)]
    [InlineData(null, false)]
    public async Task A_key_which_is_being_typed_is_discarded_if_the_server_changes(string? server, bool discarded)
    {
        var page = OpenSettings();
        var before = KeyInputHandler(page);

        SaveInAnotherTab(s => s with { Work = s.Work with { WorkdayMinutes = 504 }, Sync = s.Sync with { ServerUrl = server } });
        await Get<SettingsService>().ReloadAsync();

        page.WaitForAssertion(() => Assert.Equal("8:24", page.Find("input[name=workday]").GetAttribute("value")));
        Assert.Equal(discarded, KeyInputHandler(page) != before);
        Assert.Equal(discarded ? 1 : 0, page.FindAll(".server-changed-elsewhere").Count);
    }

    [Fact]
    public async Task A_sign_in_in_another_tab_replaces_the_offer_to_sign_in()
    {
        Backend.Session = new SessionInfo(true, false, null);
        var page = OpenSettings();
        page.WaitForElement(".sign-in");

        Backend.Session = new SessionInfo(true, true, "Test User");
        SaveInAnotherTab(s => s with { Sync = new SyncSettings { Enabled = true, UseAccount = true } });
        await Get<SettingsService>().ReloadAsync();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("Test User", page.Find(".account").TextContent);
            Assert.NotEmpty(page.FindAll(".sign-out"));
            Assert.Empty(page.FindAll(".sign-in"));
        });
    }

    [Fact]
    public async Task An_own_change_of_the_server_keeps_the_input_of_the_key()
    {
        var page = OpenSettings();
        var before = KeyInputHandler(page);

        await page.Find("input[name=server]").ChangeAsync(new() { Value = "https://sync.example" });

        Assert.Equal(before, KeyInputHandler(page));
        Assert.Empty(page.FindAll(".server-changed-elsewhere"));
    }

    [Fact]
    public async Task An_invalid_input_stays_when_something_else_changes()
    {
        var page = OpenSettings();
        page.Find("input[name=workday]").Change("eight");

        SaveInAnotherTab(s => s with { Sync = s.Sync with { ServerUrl = "https://sync.example" } });
        await Get<SettingsService>().ReloadAsync();

        page.WaitForAssertion(() => Assert.Equal("https://sync.example", page.Find("input[name=server]").GetAttribute("value")));
        Assert.Equal("eight", page.Find("input[name=workday]").GetAttribute("value"));
        Assert.NotEmpty(page.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task A_new_server_is_saved_although_another_tab_has_changed_it_too()
    {
        var page = OpenSettings();
        Store.SlowSettings = true;
        SaveInAnotherTab(s => s with { Sync = s.Sync with { ServerUrl = "https://other.example" } });

        var reload = Get<SettingsService>().ReloadAsync();
        await page.Find("input[name=server]").ChangeAsync(new() { Value = "https://mine.example" });
        await reload;

        Assert.Equal("https://mine.example", Store.Settings.Sync.ServerUrl);
        page.WaitForAssertion(() => Assert.Equal("https://mine.example", page.Find("input[name=server]").GetAttribute("value")));
    }

    [Fact]
    public async Task An_earlier_save_does_not_replace_a_newer_input()
    {
        var page = OpenSettings();
        Store.SlowSettings = true;

        var saves = Task.WhenAll(
            page.Find("input[name=server]").ChangeAsync(new() { Value = "https://mine.example" }),
            page.Find("input[name=workday]").ChangeAsync(new() { Value = "8:24" }));
        await page.Find("input[name=server]").ChangeAsync(new() { Value = "ftp://mine.example" });
        await page.Find("input[name=workday]").ChangeAsync(new() { Value = "eight" });
        await saves;

        Assert.Equal("ftp://mine.example", page.Find("input[name=server]").GetAttribute("value"));
        Assert.Equal("eight", page.Find("input[name=workday]").GetAttribute("value"));
        Assert.Equal(2, page.FindAll("[role=alert]").Count);
    }

    [Fact]
    public async Task The_language_shown_is_the_one_in_use()
    {
        Store.Settings = Store.Settings with { Language = "de" };
        var page = OpenSettings();

        SaveInAnotherTab(s => s with { Language = "en", Work = s.Work with { WorkdayMinutes = 504 } });
        await Get<SettingsService>().ReloadAsync();

        page.WaitForAssertion(() => Assert.Equal("8:24", page.Find("input[name=workday]").GetAttribute("value")));
        Assert.Equal("de", page.Find("select[name=language]").GetAttribute("value"));
        Assert.Equal("de", OpenSettings().Find("select[name=language]").GetAttribute("value"));
    }

    [Fact]
    public async Task The_target_follows_a_workday_changed_in_another_tab()
    {
        await Seed(8);
        var page = Render<WeekPage>(p => p.Add(x => x.DateText, "2026-12-24"));
        Assert.Equal("8:00", page.WaitForElement(".totals dd.target").TextContent);

        SaveInAnotherTab(s => s with { Work = s.Work with { WorkdayMinutes = 504 } });
        await Get<SettingsService>().ReloadAsync();

        page.WaitForAssertion(() => Assert.Equal("8:24", page.Find(".totals dd.target").TextContent));
    }

    private IRenderedComponent<SettingsPage> OpenSettings()
    {
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    /// <summary>Text which was not submitted exists only in the browser. It is lost exactly when the element is a new one with a new handler.</summary>
    private static string? KeyInputHandler(IRenderedComponent<SettingsPage> page) =>
        page.Find("input[name=api-key]").GetAttribute("blazor:onchange");

    private void SaveInAnotherTab(Func<AppSettings, AppSettings> change) => Store.Settings = change(Store.Settings);

    private sealed class RequestRecorder(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<(string Host, string Key)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.Host, request.Headers.GetValues(ApiRoutes.ApiKeyHeader).Single()));
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>The first load has read the settings, but returns them only when the test allows it.</summary>
    private sealed class BlockingStore : ISettingsStore
    {
        private AppSettings _settings = new();
        private bool _loaded;

        public TaskCompletionSource FirstLoad { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
        {
            var settings = _settings;
            if (!_loaded)
            {
                _loaded = true;
                await FirstLoad.Task;
            }

            return settings;
        }

        public Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken ct = default) =>
            Task.FromResult(_settings = change(_settings));
    }
}
