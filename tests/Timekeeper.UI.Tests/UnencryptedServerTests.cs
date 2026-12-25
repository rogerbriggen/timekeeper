using System.Globalization;
using Bunit;
using Timekeeper.Core.Model;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class UnencryptedServerTests : AppContextBase
{
    private const string Unencrypted = "http://sync.example";

    private IRenderedComponent<SettingsPage> Open(SyncSettings sync)
    {
        Store.Settings = Store.Settings with { Sync = sync };
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    [Theory]
    [InlineData("de", Unencrypted, "https://")]
    [InlineData("en", Unencrypted, "https://")]
    [InlineData("en", "sync.example", "leave it empty")]
    public void The_address_is_rejected_with_the_reason_and_nothing_changes(string language, string server, string message)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var before = new SyncSettings { Enabled = true, ServerUrl = "https://sync.example", ApiKey = "test-key" };
        var page = Open(before);

        page.Find("input[name=server]").Change(server);

        Assert.Equal(before, Store.Settings.Sync);
        Assert.Equal(server, page.Find("input[name=server]").GetAttribute("value"));
        Assert.Equal("true", page.Find("input[name=server]").GetAttribute("aria-invalid"));
        Assert.Contains(message, page.Find(".server-error").TextContent);
        Assert.Equal(server != Unencrypted, page.Find(".server-error").TextContent.Contains(language == "de" ? "leer" : "empty"));
    }

    [Theory]
    [InlineData("http://localhost:5080")]
    [InlineData("http://127.0.0.1:5080")]
    public void This_device_does_not_need_https(string server)
    {
        var page = Open(new SyncSettings());

        page.Find("input[name=server]").Change(server);

        Assert.Equal(server, Store.Settings.Sync.ServerUrl);
        Assert.Empty(page.FindAll(".server-error"));
    }

    [Fact]
    public async Task An_address_stored_before_is_not_used_and_the_settings_say_why()
    {
        await Seed(8);
        var page = Open(new SyncSettings { Enabled = true, ServerUrl = Unencrypted, ApiKey = "test-key" });
        Assert.NotEmpty(page.FindAll(".server-error"));

        await Get<SyncService>().SyncNowAsync();

        Assert.Equal(0, Backend.Requests);
        page.WaitForAssertion(() => Assert.Contains("https://", page.Find(".sync-status").TextContent));
    }

    [Fact]
    public void No_access_can_be_set_up_for_an_address_stored_before()
    {
        var before = new SyncSettings { ServerUrl = Unencrypted };
        var page = Open(before);

        page.Find("input[name=api-key]").Change("other-key");
        page.Find("input[name=sync-enabled]").Change(true);

        Assert.Equal(before, Store.Settings.Sync);
        Assert.NotEmpty(page.FindAll(".server-error"));
    }
}
