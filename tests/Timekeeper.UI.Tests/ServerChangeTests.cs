using Bunit;
using Timekeeper.Core.Model;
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
    [InlineData(Server, "http://sync.example")]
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
