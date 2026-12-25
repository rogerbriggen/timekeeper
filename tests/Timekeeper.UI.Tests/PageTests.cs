using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class AddPageTests : AppContextBase
{
    private BunitNavigationManager Navigation => (BunitNavigationManager)Get<NavigationManager>();

    private IRenderedComponent<AddPage> Open(string query)
    {
        Get<NavigationManager>().NavigateTo("add" + query);
        return Render<AddPage>();
    }

    [Fact]
    public void Adds_the_current_time_exactly_once_and_replaces_itself_in_the_history()
    {
        var page = Open("");
        page.Render();
        page.Render();

        var entry = Assert.Single(Store.All);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero), entry.Timestamp);
        Assert.Equal("http://localhost/", Navigation.Uri);
        Assert.True(Navigation.History.First().Options.ReplaceHistoryEntry);
        Assert.NotNull(Get<ToastService>().Current?.Action);
    }

    [Fact]
    public void Date_time_and_note_are_taken_from_the_link()
    {
        Open("?date=2026-12-23&time=08:15&note=Homeoffice");

        var entry = Assert.Single(Store.All);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 8, 15, 0, TimeSpan.Zero), entry.Timestamp);
        Assert.Equal("Homeoffice", entry.Note);
        Assert.EndsWith("/day/2026-12-23", Navigation.Uri);
    }

    [Fact]
    public void A_time_without_date_means_today()
    {
        Open("?time=07:05");

        Assert.Equal(Today, Assert.Single(Store.All).Date);
    }

    [Fact]
    public async Task Undo_removes_the_added_timestamp()
    {
        Open("");

        await Get<ToastService>().Current!.Action!();

        Assert.Empty(Store.Active);
    }

    [Theory]
    [InlineData("?inactive=true", true)]
    [InlineData("?inactive=TRUE&note=Home", true)]
    [InlineData("?inactive=1&date=2026-12-23&time=08:15", true)]
    [InlineData("?inactive=False", false)]
    [InlineData("?inactive=0", false)]
    public void The_link_can_add_an_inactive_timestamp(string query, bool inactive)
    {
        Open(query);

        Assert.Equal(inactive, Assert.Single(Store.All).IsInactive);
        Assert.Equal(inactive, Get<ToastService>().Current!.Message.StartsWith("Inaktiver", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("?date=2026-12-24")]
    [InlineData("?date=24.12.2026&time=08:00")]
    [InlineData("?time=25:00")]
    [InlineData("?date=2026-02-30&time=08:00")]
    [InlineData("?inactive=yes")]
    [InlineData("?inactive=")]
    public void Invalid_parameters_add_nothing_and_show_an_error(string query)
    {
        var page = Open(query);

        Assert.Empty(Store.All);
        Assert.NotEmpty(page.Find("[role=alert]").TextContent);
        Assert.Contains("add", Navigation.Uri);
    }
}

public sealed class DayPageTests : AppContextBase
{
    private IRenderedComponent<DayPage> Open(string? date = null)
    {
        var page = Render<DayPage>(p => p.Add(x => x.DateText, date));
        page.WaitForElement(".summary");
        return page;
    }

    private static string Text(IRenderedComponent<DayPage> page, string selector) => page.Find(selector).TextContent.Trim();

    [Fact]
    public async Task Stamps_are_labelled_by_position_and_an_open_one_runs_on()
    {
        await Seed(13);
        await Seed(8);
        await Seed(12);

        var page = Open();

        Assert.Equal(["Ein", "Aus", "Ein"], page.FindAll(".entry .tag").Select(e => e.TextContent));
        Assert.Equal("4:00", Text(page, ".entry .slice"));
        Assert.Equal("6:00", Text(page, "dd.worked"));
        Assert.Equal("-2:00", Text(page, ".diff.negative"));
        Assert.Contains("Aus", Text(page, ".stamp .next"));

        Time.Advance(TimeSpan.FromMinutes(1));
        page.WaitForAssertion(() => Assert.Equal("6:01", Text(page, "dd.worked")));
    }

    [Fact]
    public async Task A_past_day_with_an_open_stamp_is_incomplete_and_stamping_still_goes_to_today()
    {
        var yesterday = Today.AddDays(-1);
        await Seed(8, date: yesterday);

        var page = Open("2026-12-23");

        Assert.NotNull(page.Find(".state.incomplete"));
        Assert.Equal("0:00", Text(page, "dd.worked"));
        Assert.Contains("Ein", Text(page, ".stamp .next"));

        page.Find(".stamp").Click();

        page.WaitForAssertion(() => Assert.Equal(Today, Store.Active.Single(e => e.Date != yesterday).Date));
        Assert.Equal("http://localhost/", Get<NavigationManager>().Uri);
    }

    [Fact]
    public async Task Overtime_is_signed_and_marked_as_positive()
    {
        await Seed(6);
        await Seed(15);

        var page = Open();

        Assert.Equal("+1:00", Text(page, ".diff.positive"));
    }

    [Fact]
    public void The_start_page_moves_to_the_new_day_at_midnight()
    {
        var page = Open();

        Time.Advance(TimeSpan.FromHours(9));

        page.WaitForAssertion(() => Assert.Contains("25. Dezember 2026", Text(page, "h1")));
    }

    [Fact]
    public void An_invalid_date_shows_today()
    {
        var page = Open("tomorrow");

        Assert.Contains("24. Dezember 2026", Text(page, "h1"));
    }

    [Theory]
    [InlineData("0:30", true, -30)]
    [InlineData("-0:30", false, -30)]
    [InlineData("1,5", false, 90)]
    public void Hours_can_be_added_and_subtracted(string input, bool subtract, int expected)
    {
        var page = Open();
        page.Find(".add-hours").Click();
        if (subtract)
        {
            page.Find("input[value=minus]").Change("minus");
        }

        page.Find("input[name=duration]").Input(input);
        page.Find("dialog form").Submit();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll("dialog")));
        Assert.Equal(expected, Assert.Single(Store.All).DurationMinutes);
    }

    [Fact]
    public void An_unusable_duration_keeps_the_dialog_open()
    {
        var page = Open();
        page.Find(".add-hours").Click();

        page.Find("input[name=duration]").Input("25:00");
        page.Find("dialog form").Submit();

        Assert.Empty(Store.All);
        Assert.NotNull(page.Find("dialog [role=alert]"));
    }

    [Fact]
    public async Task Deleting_in_the_dialog_can_be_undone()
    {
        await Seed(8);
        var page = Open();

        page.Find(".entry").Click();
        page.Find("dialog .delete").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".entry")));
        await page.InvokeAsync(Get<ToastService>().Current!.Action!);
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".entry")));
    }
}

public sealed class InactiveStampTests : AppContextBase
{
    private IRenderedComponent<DayPage> Open()
    {
        var page = Render<DayPage>();
        page.WaitForElement(".summary");
        return page;
    }

    private static string[] Tags(IRenderedComponent<DayPage> page) =>
        [.. page.FindAll(".entry").Select(e => $"{e.QuerySelector(".tag")!.TextContent} {e.QuerySelector(".time")!.TextContent}")];

    [Fact]
    public async Task They_are_listed_in_order_without_affecting_pairs_and_totals()
    {
        await Seed(8);
        await Seed(9, inactive: true);
        await Seed(12);
        await Seed(7, inactive: true);
        await Seed(13);
        await Seed(14, inactive: true);

        var page = Open();

        Assert.Equal(
            ["Inaktiv 07:00", "Ein 08:00", "Inaktiv 09:00", "Aus 12:00", "Ein 13:00", "Inaktiv 14:00"],
            Tags(page));
        Assert.Equal("4:00", page.Find(".entry .slice").TextContent);
        Assert.Equal("6:00", page.Find("dd.worked").TextContent);
        Assert.Contains("2:00", page.Find(".open-slice").TextContent);
        Assert.Contains("Aus", page.Find(".stamp .next").TextContent);
        Assert.Equal("Aktivieren: Zeitstempel 07:00", page.Find(".activate").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task A_day_with_only_inactive_stamps_is_not_empty_and_starts_with_in()
    {
        await Seed(8, inactive: true);

        var page = Open();

        Assert.DoesNotContain("Keine Einträge", page.Markup);
        Assert.NotNull(page.Find(".inactive-hint"));
        Assert.Contains("Ein", page.Find(".stamp .next").TextContent);
        Assert.Equal("0:00", page.Find("dd.worked").TextContent);
    }

    [Fact]
    public async Task Activating_counts_the_stamp_with_its_time_and_can_be_undone()
    {
        var entry = await Seed(8, inactive: true);
        var page = Open();

        page.Find(".activate").Click();

        page.WaitForAssertion(() => Assert.Equal(["Ein 08:00"], Tags(page)));
        Assert.Equal(entry.Timestamp, Assert.Single(Store.Active).Timestamp);
        Assert.Equal("7:00", page.Find("dd.worked").TextContent);

        await page.InvokeAsync(Get<ToastService>().Current!.Action!);

        page.WaitForAssertion(() => Assert.Equal(["Inaktiv 08:00"], Tags(page)));
        Assert.True(Assert.Single(Store.Active).IsInactive);
    }

    [Fact]
    public async Task Activation_does_nothing_for_an_active_deleted_or_unknown_entry()
    {
        var service = Get<EntryService>();
        var active = await Seed(8);
        var deleted = await Seed(9, inactive: true);
        await service.DeleteAsync(deleted.Id);

        Assert.Null(await service.ActivateAsync(active.Id));
        Assert.Null(await service.ActivateAsync(deleted.Id));
        Assert.Null(await service.DeactivateAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Saving_in_the_dialog_sets_the_time_and_activates()
    {
        await Seed(8, inactive: true);
        var page = Open();

        page.Find(".entry.inactive").Click();
        Assert.Equal("08:00", page.Find("input[name=time]").GetAttribute("value"));
        Assert.Equal("Aktivieren", page.Find("dialog button[type=submit]").TextContent);
        page.Find("input[name=time]").Change("08:10");
        page.Find("dialog form").Submit();

        page.WaitForAssertion(() => Assert.Equal(["Ein 08:10"], Tags(page)));
        Assert.False(Assert.Single(Store.Active).IsInactive);
    }

    [Fact]
    public async Task Week_and_month_mark_days_with_inactive_stamps()
    {
        await Seed(8, inactive: true);
        await Seed(9, inactive: true);

        var week = Render<WeekPage>(p => p.Add(x => x.DateText, "2026-12-24"));
        var month = Render<MonthPage>(p => p.Add(x => x.DateText, "2026-12-24"));

        Assert.Equal("2 inaktiv", week.WaitForElement(".inactive-count").TextContent);
        Assert.Equal("2 inaktiv", Assert.Single(month.FindAll(".inactive-count")).TextContent);
    }
}

public sealed class PeriodPageTests : AppContextBase
{
    private async Task SeedDay(int day, int from, int to)
    {
        await Seed(from, date: new DateOnly(2026, 12, day));
        await Seed(to, date: new DateOnly(2026, 12, day));
    }

    [Fact]
    public async Task The_week_counts_the_target_of_due_days_only()
    {
        await SeedDay(21, 8, 17);
        await SeedDay(23, 8, 15);

        var page = Render<WeekPage>(p => p.Add(x => x.DateText, "2026-12-24"));

        var totals = page.WaitForElement(".totals");
        Assert.Equal("16:00", totals.QuerySelector("dd.worked")!.TextContent);
        Assert.Equal("32:00", totals.QuerySelector("dd.target")!.TextContent);
        Assert.Equal("-16:00", totals.QuerySelector(".diff")!.TextContent);
        Assert.Contains("40:00", totals.TextContent);
        Assert.Equal(7, page.FindAll(".days tbody tr").Count);
    }

    [Fact]
    public async Task The_month_has_totals_per_week_and_for_the_month()
    {
        await SeedDay(14, 8, 17);
        await SeedDay(21, 8, 12);

        var page = Render<MonthPage>(p => p.Add(x => x.DateText, "2026-12-24"));

        Assert.Equal("13:00", page.WaitForElement(".totals dd.worked").TextContent);
        Assert.Equal(31, page.FindAll(".days tbody tr").Count);
        var weeks = page.FindAll(".week-total").Select(w => w.QuerySelector(".num")!.LastChild!.TextContent.Trim());
        Assert.Equal(["0:00", "0:00", "9:00", "4:00", "0:00"], weeks);
    }

    [Fact]
    public async Task The_shown_month_is_exported_as_pdf()
    {
        await SeedDay(14, 8, 17);
        var page = Render<MonthPage>(p => p.Add(x => x.DateText, "2026-11-10"));

        page.WaitForElement(".export-pdf").Click();

        page.WaitForAssertion(() => Assert.Equal("timekeeper_2026-11-01_2026-11-30.pdf", Assert.Single(Platform.SavedFiles)));
        Assert.Contains("timekeeper_2026-11-01_2026-11-30.pdf", Get<ToastService>().Current!.Message);
        Assert.Empty(page.FindAll(".error"));
    }
}

public sealed class SettingsPageTests : AppContextBase
{
    private IRenderedComponent<SettingsPage> Open()
    {
        var page = Render<SettingsPage>();
        page.WaitForElement("input[name=workday]");
        return page;
    }

    [Theory]
    [InlineData("8:24", 504, false)]
    [InlineData("8.5", 510, false)]
    [InlineData("0", 480, true)]
    [InlineData("25:00", 480, true)]
    [InlineData("eight", 480, true)]
    public void The_workday_length_is_validated(string input, int stored, bool error)
    {
        var page = Open();

        page.Find("input[name=workday]").Change(input);

        Assert.Equal(stored, Store.Settings.Work.WorkdayMinutes);
        Assert.Equal(error, page.FindAll("[role=alert]").Count > 0);
    }

    [Fact]
    public void Only_web_addresses_are_accepted_as_server()
    {
        var page = Open();

        page.Find("input[name=server]").Change("ftp://files.example");
        Assert.Null(Store.Settings.Sync.ServerUrl);
        Assert.NotEmpty(page.FindAll("[role=alert]"));

        page.Find("input[name=server]").Change(" https://sync.example/ ");
        Assert.Equal("https://sync.example/", Store.Settings.Sync.ServerUrl);
        Assert.Equal("https://sync.example/api/v1/stamps", page.Find(".stamp-url").TextContent);
    }

    [Fact]
    public void Workdays_are_toggled_and_the_add_link_is_absolute()
    {
        var page = Open();

        page.FindAll(".chip.workday")[5].Click();
        page.FindAll(".chip.workday")[0].Click();

        Assert.Equal(
            [DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday],
            Store.Settings.Work.Workdays);
        Assert.Equal("https://time.example/add", page.Find(".add-link").TextContent);
    }
}
