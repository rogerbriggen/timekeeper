using Bunit;
using Microsoft.AspNetCore.Components;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>The access to the sync belongs to one server and must never reach another one.</summary>
public sealed class ServerChangeTests : AppContextBase
{
    private const string Server = "https://sync.example";

    private IRenderedComponent<SettingsPage> Open(string? server, bool useAccount = false)
    {
        Store.Settings = Store.Settings with
        {
            Sync = new SyncSettings { Enabled = true, ServerUrl = server, ApiKey = "test-key", UseAccount = useAccount },
        };
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    [Theory]
    [InlineData(null, "https://other.example")]
    [InlineData(Server, "https://other.example")]
    [InlineData(Server, "https://sync.example:8443")]
    [InlineData(Server, "https://sync.example/time")]
    [InlineData(Server, "http://localhost:5080")]
    [InlineData(Server, "")]
    public void Another_server_removes_the_access_and_turns_the_sync_off(string? before, string after)
    {
        var page = Open(before);

        page.Find("input[name=server]").Change(after);

        Assert.Equal(new SyncSettings { ServerUrl = after.Length == 0 ? null : after }, Store.Settings.Sync);
        Assert.False(page.Find("input[name=sync-enabled]").HasAttribute("checked"));
        Assert.NotEmpty(page.FindAll(".server-changed"));
        Assert.NotEmpty(page.FindAll(".sync-upload"));
    }

    [Fact]
    public void Another_server_ends_the_use_of_the_account()
    {
        var page = Open(null, useAccount: true);

        page.Find("input[name=server]").Change(Server);

        Assert.Equal(new SyncSettings { ServerUrl = Server }, Store.Settings.Sync);
    }

    [Fact]
    public void A_sign_in_which_returns_after_the_change_to_another_server_is_not_accepted()
    {
        var attempt = Guid.NewGuid();
        var page = Open(null);
        Store.Settings = Store.Settings with { Sync = Store.Settings.Sync with { SignInAttempt = attempt } };
        page.Find("input[name=server]").Change(Server);
        page.Find("input[name=api-key]").Change("other-key");
        Backend.Session = new SessionInfo(true, true, "Test User");

        Get<NavigationManager>().NavigateTo($"settings?signin=ok&attempt={attempt}");
        var returned = Render<SettingsPage>();

        returned.WaitForElement("[role=alert]");
        Assert.Equal(new SyncSettings { ServerUrl = Server, ApiKey = "other-key" }, Store.Settings.Sync);
    }

    [Theory]
    [InlineData(null, "  ")]
    [InlineData(Server, " https://sync.example ")]
    [InlineData(Server, "https://sync.example/")]
    [InlineData("https://sync.example/", Server)]
    public void Another_spelling_of_the_same_server_keeps_the_access(string? before, string after)
    {
        var page = Open(before);

        page.Find("input[name=server]").Change(after);

        Assert.True(Store.Settings.Sync is { Enabled: true, ApiKey: "test-key" });
        Assert.Empty(page.FindAll(".server-changed, .sync-upload"));
    }

    [Fact]
    public void An_invalid_address_changes_nothing()
    {
        var page = Open(Server);
        var before = Store.Settings.Sync;

        page.Find("input[name=server]").Change("ftp://other.example");

        Assert.Equal(before, Store.Settings.Sync);
    }

    [Fact]
    public async Task Nothing_is_sent_to_another_server_until_the_sync_is_turned_on_again()
    {
        await Seed(8);
        var page = Open(Server);

        page.Find("input[name=server]").Change("https://other.example");
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        page.Find("input[name=api-key]").Change("other-key");
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        Assert.Equal(0, Backend.Requests);

        page.Find("input[name=sync-enabled]").Change(true);
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        Assert.Equal(1, Backend.Requests);
        Assert.Empty(page.FindAll(".server-changed, .sync-upload"));
    }

    [Theory]
    [InlineData("input[name=api-key]", "other-key")]
    [InlineData("input[name=sync-enabled]", true)]
    public void A_server_changed_in_another_tab_has_to_be_confirmed(string input, object value)
    {
        var page = Open(Server);
        page.Find("input[name=sync-enabled]").Change(false);
        var stored = new SyncSettings { ServerUrl = "https://other.example" };
        Store.Settings = Store.Settings with { Sync = stored };

        page.Find(input).Change(value);

        Assert.Equal(stored, Store.Settings.Sync);
        Assert.Equal(stored.ServerUrl, page.Find("input[name=server]").GetAttribute("value"));
        Assert.NotEmpty(page.FindAll(".server-changed-elsewhere"));

        page.Find(input).Change(value);

        Assert.NotEqual(stored, Store.Settings.Sync);
        Assert.Empty(page.FindAll(".server-changed-elsewhere"));
    }

    [Theory]
    [InlineData("input[name=api-key]", "")]
    [InlineData("input[name=sync-enabled]", false)]
    public void Access_can_be_removed_although_another_tab_has_changed_the_server(string input, object value)
    {
        var page = Open(Server);
        var stored = Store.Settings.Sync with { ServerUrl = "https://other.example" };
        Store.Settings = Store.Settings with { Sync = stored };

        page.Find(input).Change(value);

        Assert.True(Store.Settings.Sync is { Enabled: false } or { ApiKey: null });
    }

    [Fact]
    public async Task Quick_inputs_do_not_confirm_an_address_which_was_not_shown_yet()
    {
        var page = Open(Server);
        page.Find("input[name=sync-enabled]").Change(false);
        var stored = new SyncSettings { ServerUrl = "https://other.example" };
        Store.Settings = Store.Settings with { Sync = stored };
        Store.SlowSettings = true;

        var key = page.Find("input[name=api-key]").ChangeAsync("other-key");
        var enable = page.Find("input[name=sync-enabled]").ChangeAsync(true);
        await Task.WhenAll(key, enable);

        Assert.Equal(stored, Store.Settings.Sync);
        Assert.Equal(stored.ServerUrl, page.Find("input[name=server]").GetAttribute("value"));
    }

    [Theory]
    [InlineData("input[name=server]", "https://third.example")]
    [InlineData("input[name=api-key]", "other-key")]
    public async Task An_address_entered_while_an_earlier_input_is_saved_stays(string input, string value)
    {
        var page = Open(Server);
        Store.Settings = Store.Settings with { Sync = new SyncSettings { ServerUrl = "https://other.example" } };
        Store.SlowSettings = true;

        var earlier = page.Find(input).ChangeAsync(value);
        var invalid = page.Find("input[name=server]").ChangeAsync("other.example");
        await Task.WhenAll(earlier, invalid);
        await page.Find("input[name=sync-enabled]").ChangeAsync(true);

        Assert.Equal("other.example", page.Find("input[name=server]").GetAttribute("value"));
        Assert.NotEmpty(page.FindAll("[role=alert]"));
        Assert.True(Store.Settings.Sync is { Enabled: false, ApiKey: null });
    }

    [Theory]
    [InlineData(Server, "other.example")]
    [InlineData(null, "/")]
    public void Access_is_not_accepted_next_to_an_invalid_address(string? before, string invalid)
    {
        var page = Open(before);
        page.Find("input[name=sync-enabled]").Change(false);
        var stored = Store.Settings.Sync;

        page.Find("input[name=server]").Change(invalid);
        page.Find("input[name=api-key]").Change("other-key");
        page.Find("input[name=sync-enabled]").Change(true);

        Assert.Equal(stored, Store.Settings.Sync);
        Assert.NotEmpty(page.FindAll("[role=alert]"));
        Assert.Equal(invalid, page.Find("input[name=server]").GetAttribute("value"));
    }

    [Fact]
    public void Without_a_previous_access_there_is_nothing_to_report()
    {
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");

        page.Find("input[name=server]").Change(Server);

        Assert.Equal(new SyncSettings { ServerUrl = Server }, Store.Settings.Sync);
        Assert.Empty(page.FindAll(".server-changed"));
    }
}
