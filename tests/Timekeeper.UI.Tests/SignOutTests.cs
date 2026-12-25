using Bunit;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>Signing out ends the access to the backend, but keeps the entries on the device.</summary>
public sealed class SignOutTests : AppContextBase
{
    private static readonly SyncSettings Account = new() { Enabled = true, UseAccount = true };

    private IRenderedComponent<SettingsPage> Open(SyncSettings sync)
    {
        Store.Settings = Store.Settings with { Sync = sync };
        Backend.Session = new SessionInfo(true, true, "Test User");
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    [Fact]
    public void Signing_out_turns_the_sync_off_and_removes_every_access()
    {
        // A key can still be stored from a sign-in with an older version of the app.
        var page = Open(Account with { ApiKey = "test-key", SignInAttempt = Guid.NewGuid() });

        page.WaitForElement(".sign-out").Click();

        page.WaitForElement(".signed-out");
        Assert.Equal(new SyncSettings(), Store.Settings.Sync);
        Assert.False(Backend.Session.IsSignedIn);
        Assert.False(page.Find("input[name=sync-enabled]").HasAttribute("checked"));
        page.WaitForElement(".sign-in");
        Assert.Empty(page.FindAll(".sign-out, .account"));
    }

    [Fact]
    public async Task Nothing_is_sent_after_the_sign_out_until_a_key_is_entered_and_the_sync_is_turned_on()
    {
        var entry = await Seed(8);
        var page = Open(Account with { ApiKey = "test-key" });

        await page.WaitForElement(".sign-out").ClickAsync();
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        page.Find("input[name=api-key]").Change("new-key");
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        Assert.Equal(0, Backend.Requests);
        Assert.Equal(entry, Assert.Single(Store.Active));

        page.Find("input[name=sync-enabled]").Change(true);
        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        Assert.Equal(1, Backend.Requests);
        Assert.True(Backend.LastRequestHadKey);
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Fact]
    public async Task A_sign_out_in_another_tab_is_followed_with_the_next_sync()
    {
        var page = Open(Account);
        page.WaitForElement(".sign-out");

        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        Backend.Session = new SessionInfo(true, false, null);
        await Seed(8);
        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(0, Backend.Requests);
        page.WaitForElement(".signed-out");
        page.WaitForElement(".sign-in");
        Assert.Empty(page.FindAll(".sign-out, .account"));
    }

    [Fact]
    public async Task A_sign_out_in_another_tab_replaces_the_message_about_a_failed_one()
    {
        var page = Open(Account);
        Backend.Unreachable = true;
        page.WaitForElement(".sign-out").Click();
        page.WaitForElement("[role=alert]");

        Backend.Unreachable = false;
        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        Backend.Session = new SessionInfo(true, false, null);
        await Get<SettingsService>().ReloadAsync();

        page.WaitForElement(".signed-out");
        Assert.Empty(page.FindAll("[role=alert]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_account_which_is_no_longer_used_is_reported_as_a_sign_out_only_if_the_session_has_ended(bool offline)
    {
        var page = Open(Account);
        page.WaitForElement(".sign-out");

        var before = Backend.SessionRequests;
        Backend.Unreachable = offline;

        // Another tab has changed the server and then changed it back.
        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        await Get<SettingsService>().ReloadAsync();

        page.WaitForElement("input[name=api-key]");
        page.WaitForAssertion(() => Assert.Equal(offline ? 0 : 1, page.FindAll(".sign-in").Count));
        Assert.Equal(offline ? before : before + 1, Backend.SessionRequests);
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Fact]
    public async Task An_earlier_answer_about_the_session_does_not_confirm_a_sign_out()
    {
        var page = Open(Account);
        page.WaitForElement(".sign-out");
        Backend.Session = new SessionInfo(true, false, null);
        await Get<SettingsService>().UpdateAsync(s => s with { Sync = s.Sync with { UseAccount = false } });
        await Get<SettingsService>().UpdateAsync(s => s with { Sync = Account });
        page.WaitForElement(".sign-in");

        // The new answer never arrives.
        Backend.SessionDelay = new TaskCompletionSource().Task;
        Store.Settings = Store.Settings with { Sync = new SyncSettings() };
        await Get<SettingsService>().ReloadAsync();

        page.WaitForElement("input[name=api-key]");
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_session_which_the_sync_does_not_use_can_be_ended(bool withKey)
    {
        var before = withKey ? new SyncSettings { Enabled = true, ServerUrl = "https://sync.example", ApiKey = "other-key" } : new SyncSettings();
        var page = Open(before with { SignInAttempt = Guid.NewGuid() });
        page.WaitForAssertion(() => Assert.Contains("Test User", page.Find(".account").TextContent));

        page.Find(".sign-out").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".sign-out, .account")));
        Assert.False(Backend.Session.IsSignedIn);
        Assert.Equal(before, Store.Settings.Sync);
        Assert.Equal(withKey ? 0 : 1, page.FindAll(".signed-out").Count);
    }

    [Fact]
    public void A_late_sign_out_keeps_what_was_set_up_in_another_tab_since_then()
    {
        var page = Open(Account);
        var button = page.WaitForElement(".sign-out");
        var newer = new SyncSettings { Enabled = true, ServerUrl = "https://sync.example", ApiKey = "other-key" };
        Store.Settings = Store.Settings with { Sync = newer };

        button.Click();

        page.WaitForAssertion(() => Assert.Equal(newer.ServerUrl, page.Find("input[name=server]").GetAttribute("value")));
        Assert.Equal(newer, Store.Settings.Sync);
        Assert.False(Backend.Session.IsSignedIn);
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Fact]
    public void Another_server_is_not_reported_as_a_sign_out()
    {
        var page = Open(Account);

        page.Find("input[name=server]").Change("https://sync.example");

        Assert.NotEmpty(page.FindAll(".server-changed"));
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Fact]
    public void Offline_the_sign_out_changes_nothing()
    {
        var before = Account with { ApiKey = "test-key" };
        var page = Open(before);
        var button = page.WaitForElement(".sign-out");
        Backend.Unreachable = true;

        button.Click();

        page.WaitForElement("[role=alert]");
        Assert.Equal(before, Store.Settings.Sync);
        Assert.Empty(page.FindAll(".signed-out"));
    }

    [Fact]
    public async Task A_change_of_the_server_during_the_sign_out_does_not_keep_the_ended_session()
    {
        var page = Open(Account);
        page.WaitForElement(".sign-out");
        var answer = new TaskCompletionSource();
        Backend.SignOutDelay = answer.Task;

        var signOut = page.Find(".sign-out").ClickAsync();
        await page.Find("input[name=server]").ChangeAsync("https://sync.example");
        page.WaitForAssertion(() => Assert.Contains("Test User", page.Find(".account").TextContent));
        answer.SetResult();
        await signOut;

        Assert.Empty(page.FindAll(".sign-out, .account"));
        Assert.Equal(new SyncSettings { ServerUrl = "https://sync.example" }, Store.Settings.Sync);
    }
}
