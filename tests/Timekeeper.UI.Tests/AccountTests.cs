using Bunit;
using Microsoft.AspNetCore.Components;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Layout;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class AccountTests : AppContextBase
{
    private static readonly SessionInfo SignedIn = new(true, true, "Test User");
    private static readonly Guid Attempt = new("11111111-2222-3333-4444-555555555555");

    /// <param name="result">The result with which the backend returns from a sign-in started by the app.</param>
    private IRenderedComponent<SettingsPage> Open(string? result = null)
    {
        if (result is not null)
        {
            Store.Settings = Store.Settings with { Sync = Store.Settings.Sync with { SignInAttempt = Attempt } };
        }

        return OpenLink(result switch
        {
            null => "settings",
            "ok" => $"settings?signin=ok&attempt={Attempt}",
            _ => $"settings?signin={result}",
        });
    }

    private IRenderedComponent<SettingsPage> OpenLink(string address)
    {
        Get<NavigationManager>().NavigateTo(address);
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    private void UseAccount() =>
        Store.Settings = Store.Settings with { Sync = new SyncSettings { Enabled = true, UseAccount = true, ApiKey = "test-key" } };

    [Fact]
    public void Without_support_by_the_server_only_the_key_is_offered()
    {
        var page = Open();

        Assert.NotEmpty(page.FindAll("input[name=api-key]"));
        Assert.Empty(page.FindAll(".sign-in, .sign-out, .account"));
    }

    [Fact]
    public void The_sign_in_leaves_the_app()
    {
        Backend.Session = new SessionInfo(true, false, null);
        var page = Open();

        page.WaitForElement(".sign-in").Click();

        page.WaitForAssertion(() => Assert.Contains(ApiRoutes.SignIn, Get<NavigationManager>().Uri));
        Assert.NotNull(Store.Settings.Sync.SignInAttempt);
        Assert.EndsWith($"{ApiRoutes.SignIn}?attempt={Store.Settings.Sync.SignInAttempt}", Get<NavigationManager>().Uri);
        Assert.False(Store.Settings.Sync.UseAccount);
    }

    [Fact]
    public async Task After_the_sign_in_the_session_is_used_instead_of_the_key()
    {
        Store.Settings = Store.Settings with { Sync = new SyncSettings { ApiKey = "test-key" } };
        Backend.Session = SignedIn;
        Backend.RequiresSession = true;

        var page = Open("ok");

        page.WaitForAssertion(() => Assert.Contains("Test User", page.Find(".account").TextContent));
        Assert.True(Store.Settings.Sync is { Enabled: true, UseAccount: true });
        Assert.Empty(page.FindAll("input[name=api-key], .sign-in"));
        Assert.EndsWith("/settings", Get<NavigationManager>().Uri);

        await WaitForSync(() => Time.Advance(SyncService.Debounce));
        Assert.Equal(SyncStatus.Success, Get<SyncService>().LastResult!.Status);
        Assert.False(Backend.LastRequestHadKey);
    }

    [Fact]
    public void After_the_sign_in_the_key_is_no_longer_stored()
    {
        Store.Settings = Store.Settings with
        {
            Language = "de",
            Sync = new SyncSettings { Enabled = true, ApiKey = "test-key" },
        };
        Backend.Session = SignedIn;

        var page = Open("ok");

        page.WaitForElement(".sign-out");
        Assert.Equal(new SyncSettings { Enabled = true, UseAccount = true }, Store.Settings.Sync);
        Assert.Equal("de", Store.Settings.Language);
    }

    [Theory]
    [InlineData("settings?signin=ok", false)]
    [InlineData("settings?signin=ok", true)]
    [InlineData("settings?signin=ok&attempt=", false)]
    [InlineData("settings?signin=ok&attempt=99999999-9999-9999-9999-999999999999", true)]
    public void A_foreign_link_does_not_complete_a_sign_in(string link, bool abandonedAttempt)
    {
        // The session still exists from before the change to another server.
        var before = new SyncSettings
        {
            Enabled = true,
            ServerUrl = "https://sync.example",
            ApiKey = "test-key",
            SignInAttempt = abandonedAttempt ? Attempt : null,
        };
        Store.Settings = Store.Settings with { Sync = before };
        Backend.Session = SignedIn;

        var page = OpenLink(link);

        page.WaitForElement("[role=alert]");
        Assert.Equal(before, Store.Settings.Sync);
    }

    [Fact]
    public async Task A_newer_sign_in_of_another_tab_replaces_the_older_one()
    {
        Store.Settings = Store.Settings with { Sync = new SyncSettings { ApiKey = "test-key", SignInAttempt = Attempt } };
        await Get<SettingsService>().GetAsync();
        var newer = Store.Settings.Sync with { SignInAttempt = Guid.NewGuid() };
        Store.Settings = Store.Settings with { Sync = newer };
        Backend.Session = SignedIn;

        var page = OpenLink($"settings?signin=ok&attempt={Attempt}");

        page.WaitForElement("[role=alert]");
        Assert.Equal(newer, Store.Settings.Sync);
    }

    [Fact]
    public void No_sign_in_starts_after_another_tab_has_changed_the_server()
    {
        Backend.Session = new SessionInfo(true, false, null);
        var page = Open();
        var button = page.WaitForElement(".sign-in");
        var changed = new SyncSettings { ServerUrl = "https://sync.example", ApiKey = "other-key" };
        Store.Settings = Store.Settings with { Sync = changed };

        button.Click();

        page.WaitForElement(".server-changed-elsewhere");
        Assert.Equal(changed, Store.Settings.Sync);
        Assert.EndsWith("/settings", Get<NavigationManager>().Uri);
        Assert.Equal(changed.ServerUrl, page.Find("input[name=server]").GetAttribute("value"));
        Assert.Empty(page.FindAll(".sign-in"));
    }

    [Fact]
    public async Task The_message_about_an_ended_session_does_not_undo_a_change_of_the_server()
    {
        UseAccount();
        Backend.RequiresSession = true;
        await Get<SyncService>().SyncNowAsync();
        var layout = Render<MainLayout>();
        var button = layout.WaitForElement(".sign-in-again");
        var changed = new SyncSettings { ServerUrl = "https://sync.example", ApiKey = "other-key" };
        Store.Settings = Store.Settings with { Sync = changed };

        button.Click();

        layout.WaitForAssertion(() => Assert.EndsWith("/settings", Get<NavigationManager>().Uri));
        Assert.Equal(changed, Store.Settings.Sync);
    }

    [Fact]
    public void A_sign_in_which_cannot_be_checked_keeps_the_key()
    {
        EnableSync();
        Backend.Unreachable = true;

        var page = Open("ok");

        page.WaitForElement("[role=alert]");
        Assert.Equal(new SyncSettings { Enabled = true, ApiKey = "test-key", SignInAttempt = Attempt }, Store.Settings.Sync);
    }

    [Theory]
    [InlineData("failed", true)]
    [InlineData("ok", false)]
    public void A_failed_sign_in_changes_nothing(string result, bool signedIn)
    {
        EnableSync();
        Backend.Session = new SessionInfo(true, signedIn, null);

        var page = Open(result);

        page.WaitForElement("[role=alert]");
        Assert.False(Store.Settings.Sync.UseAccount);
        Assert.Equal("test-key", Store.Settings.Sync.ApiKey);
    }

    [Fact]
    public void Signing_out_returns_to_the_key()
    {
        UseAccount();
        Backend.Session = SignedIn;
        var page = Open();

        page.WaitForElement(".sign-out").Click();

        page.WaitForElement("input[name=api-key]");
        page.WaitForElement(".sign-in");
        Assert.False(Store.Settings.Sync.UseAccount);
        Assert.False(Backend.Session.IsSignedIn);
    }

    [Fact]
    public void Offline_the_sign_out_fails_visibly()
    {
        UseAccount();
        Backend.Unreachable = true;
        var page = Open();

        page.Find(".sign-out").Click();

        page.WaitForElement("[role=alert]");
        Assert.True(Store.Settings.Sync.UseAccount);
    }

    [Fact]
    public void Another_server_needs_a_key()
    {
        UseAccount();
        Backend.Session = SignedIn;
        var page = Open();

        page.Find("input[name=server]").Change("https://sync.example");

        Assert.False(Store.Settings.Sync.UseAccount);
        Assert.NotEmpty(page.FindAll("input[name=api-key]"));
        Assert.Empty(page.FindAll(".sign-in"));
    }

    [Fact]
    public async Task An_expired_session_is_reported_until_the_next_sign_in()
    {
        UseAccount();
        Backend.RequiresSession = true;
        var sync = Get<SyncService>();

        await sync.SyncNowAsync();
        Assert.True(sync.NeedsSignIn);

        // Being offline does not renew it.
        Backend.Unreachable = true;
        await sync.SyncNowAsync();
        Assert.True(sync.NeedsSignIn);

        Backend.Unreachable = false;
        Backend.Session = SignedIn;
        await sync.SyncNowAsync();
        Assert.False(sync.NeedsSignIn);
    }

    [Fact]
    public async Task A_wrong_key_does_not_ask_for_a_sign_in()
    {
        EnableSync();
        Backend.RequiresSession = true;

        await Get<SyncService>().SyncNowAsync();

        Assert.True(Backend.LastRequestHadKey);
        Assert.Equal(SyncStatus.Unauthorized, Get<SyncService>().LastResult!.Status);
        Assert.False(Get<SyncService>().NeedsSignIn);
    }
}
