using System.Globalization;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Timekeeper.Core.Storage;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>Links add at most two timestamps within 15 minutes without asking.</summary>
public sealed class LinkLimitTests : AppContextBase
{
    private BunitNavigationManager Navigation => (BunitNavigationManager)Get<NavigationManager>();

    private IRenderedComponent<AddPage> Open(string query = "")
    {
        Navigation.NavigateTo("add" + query);
        return Render<AddPage>();
    }

    private void UseUp()
    {
        for (var i = 0; i < LinkLimiter.Max; i++)
        {
            Open("?time=07:00");
        }

        Assert.Equal(LinkLimiter.Max, Store.All.Count);
    }

    private static void AssertAsks(IRenderedComponent<AddPage> page) => Assert.NotEmpty(page.FindAll(".confirm button"));

    [Fact]
    public void The_third_link_within_the_window_adds_nothing_and_asks()
    {
        Open();
        Time.Advance(TimeSpan.FromMinutes(10));
        Open("?inactive=true");
        Time.Advance(TimeSpan.FromMinutes(4));

        var page = Open("?date=2026-12-23&time=08:15&note=Office&inactive=true");

        AssertAsks(page);
        Assert.Equal(2, Store.All.Count);
        var text = page.Find(".confirm").TextContent;
        Assert.Contains("23. Dezember 2026", text);
        Assert.Contains("08:15", text);
        Assert.Contains("Office", text);
        Assert.Contains("inaktiv", text);
    }

    [Fact]
    public void The_window_slides()
    {
        Open();
        Time.Advance(TimeSpan.FromMinutes(10));
        Open();

        // The first one is out of the window, the second one is not.
        Time.Advance(TimeSpan.FromMinutes(5));
        Open();
        Assert.Equal(3, Store.All.Count);

        AssertAsks(Open());
        Time.Advance(TimeSpan.FromMinutes(10));
        Open();
        Assert.Equal(4, Store.All.Count);
    }

    [Fact]
    public void A_confirmed_timestamp_is_added_once_with_the_time_shown()
    {
        UseUp();
        var page = Open("?note=Office");
        Time.Advance(TimeSpan.FromMinutes(3));

        var button = page.Find(".confirm button");
        button.Click();

        var entry = Assert.Single(Store.All, e => e.Note == "Office");
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero), entry.Timestamp);
        Assert.Empty(page.FindAll(".confirm"));
        Assert.Equal("http://localhost/", Navigation.Uri);
        Assert.True(Navigation.History.First().Options.ReplaceHistoryEntry);
        Assert.NotNull(Get<ToastService>().Current?.Action);
    }

    [Fact]
    public void A_confirmed_timestamp_does_not_count()
    {
        Open();
        Time.Advance(TimeSpan.FromMinutes(10));
        Open();
        Open().Find(".confirm button").Click();
        Time.Advance(TimeSpan.FromMinutes(5));

        Open();

        Assert.Equal(4, Store.All.Count);
    }

    [Fact]
    public async Task Undo_does_not_allow_another_one()
    {
        Open();
        Open();
        await Get<ToastService>().Current!.Action!();

        AssertAsks(Open());
    }

    [Fact]
    public async Task Timestamps_added_in_the_app_do_not_count()
    {
        await Get<EntryService>().StampNowAsync();
        await Get<EntryService>().StampNowAsync();

        Open();

        Assert.Equal(3, Store.All.Count);
    }

    [Fact]
    public void An_invalid_link_does_not_count()
    {
        Open("?time=25:00");
        Open("?time=25:00");
        UseUp();
    }

    [Fact]
    public void The_question_loaded_again_later_asks_again()
    {
        UseUp();
        Open("?note=A%26B");
        Assert.True(Navigation.History.First().Options.ReplaceHistoryEntry);
        Assert.Equal("http://localhost/add?note=A%26B&confirm=true", Navigation.Uri);
        Time.Advance(TimeSpan.FromDays(1));

        var page = Render<AddPage>();

        Assert.Equal(LinkLimiter.Max, Store.All.Count);
        Assert.Contains("25. Dezember 2026, 15:00", page.Find(".confirm").TextContent);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public void The_question_keeps_the_instant_of_a_time_which_occurs_twice(int hour, int offset)
    {
        // 02:30 in Zurich, before and after the clocks go back.
        Time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));
        Time.AdjustTime(new DateTimeOffset(2026, 10, 25, hour, 30, 0, TimeSpan.Zero));
        UseUp();

        var page = Open("?note=Office");
        Time.Advance(TimeSpan.FromHours(8));
        page.Find(".confirm button").Click();

        var timestamp = Assert.Single(Store.All, e => e.Note == "Office").Timestamp!.Value;
        Assert.True(timestamp.EqualsExact(new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(offset))), $"{timestamp}");
    }

    [Fact]
    public void The_question_shows_the_time_which_is_stored_if_the_one_in_the_link_does_not_exist()
    {
        Time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));
        UseUp();

        var page = Open("?date=2026-03-29&time=02:30&note=Office");

        Assert.Contains("03:30", page.Find(".confirm").TextContent);
        page.Find(".confirm button").Click();
        Assert.Equal(3, Assert.Single(Store.All, e => e.Note == "Office").Timestamp!.Value.Hour);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_which_was_left_does_not_navigate(bool isAllowed)
    {
        Links.Result = new TaskCompletionSource<bool>();
        Open();
        var address = Navigation.Uri;
        Navigation.NavigateTo("settings");
        await DisposeComponentsAsync();

        Links.Result.SetResult(isAllowed);

        // The page continues in the queue of the renderer, so it is done when this runs.
        await Renderer.Dispatcher.InvokeAsync(() => { });

        // An allowed link was opened by the user, so its timestamp is not lost. The toast is shown on every page.
        Assert.Equal(isAllowed ? 1 : 0, Store.All.Count);
        Assert.Equal("http://localhost/settings", Navigation.Uri);

        // Going back must not add a second one, although the limit allows it.
        Links.Result = null;
        Navigation.NavigateTo(address);
        AssertAsks(Render<AddPage>());
        Assert.Equal(isAllowed ? 1 : 0, Store.All.Count);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("")]
    [InlineData("false")]
    public void A_link_with_confirm_always_asks(string value)
    {
        AssertAsks(Open("?confirm=" + value));

        Assert.Empty(Store.All);
    }

    [Fact]
    public void The_note_is_shown_as_text()
    {
        UseUp();

        var page = Open("?note=" + Uri.EscapeDataString("<img src=x onerror=alert(1)>"));

        Assert.Empty(page.FindAll("img"));
        Assert.Contains("<img src=x", page.Find(".request-note").TextContent);
    }

    [Fact]
    public void Without_the_counter_the_app_asks()
    {
        Links.Fails = true;

        var page = Open();

        AssertAsks(page);
        Assert.Empty(Store.All);
        page.Find(".confirm button").Click();
        Assert.Single(Store.All);
    }

    [Fact]
    public void After_the_clock_was_set_back_the_app_asks_for_one_window_at_most()
    {
        Links.Times.AddRange([Time.GetUtcNow().AddDays(1), Time.GetUtcNow().AddDays(1)]);

        AssertAsks(Open());
        Time.Advance(LinkLimiter.Window);
        Open();

        Assert.Single(Store.All);
    }

    [Fact]
    public void The_settings_mention_the_limit()
    {
        var page = Render<SettingsPage>();

        var text = page.WaitForElement(".link-limit").TextContent;

        Assert.Contains(LinkLimiter.Max.ToString(CultureInfo.InvariantCulture), text);
        Assert.Contains("15 Minuten", text);
    }
}

/// <summary>The same rules as countLink in store.js.</summary>
internal sealed class FakeLinkStore(TimeProvider time) : ILinkStore
{
    public List<DateTimeOffset> Times { get; } = [];

    public bool Fails { get; set; }

    /// <summary>Lets a test answer later.</summary>
    public TaskCompletionSource<bool>? Result { get; set; }

    public Task<bool> TryCountAsync(TimeSpan window, int max, CancellationToken ct = default)
    {
        if (Fails)
        {
            throw new InvalidOperationException("The storage is broken.");
        }

        if (Result is { } result)
        {
            return result.Task;
        }

        var now = time.GetUtcNow();
        List<DateTimeOffset> recent = [.. Times.Select(t => t < now ? t : now).Where(t => t > now - window)];
        var isAllowed = recent.Count < max;
        Times.Clear();
        Times.AddRange(isAllowed ? [.. recent, now] : recent);
        return Task.FromResult(isAllowed);
    }
}
