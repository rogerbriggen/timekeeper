using Bunit;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

/// <summary>An entry is edited on this device while sync stores a version from another one.</summary>
public sealed class ConcurrentEditTests : AppContextBase
{
    private static readonly DateOnly Yesterday = Today.AddDays(-1);

    private EntryService Service => Get<EntryService>();

    [Fact]
    public async Task Changing_only_the_note_keeps_the_received_day_and_time()
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), "old");
        Receive(shown with { Date = Yesterday, Timestamp = At(Yesterday, 9, 15), Note = "theirs" });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 0), "mine");

        Assert.Equal(Yesterday, saved!.Date);
        Assert.Equal(At(Yesterday, 9, 15), saved.Timestamp);
        Assert.Equal("mine", saved.Note);
        Assert.Equal(saved, Assert.Single(Store.All));
    }

    [Theory]
    [InlineData("old")]
    [InlineData(" old ")]
    public async Task Changing_only_the_time_keeps_the_received_note(string note)
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), "old");
        Receive(shown with { Note = "theirs" });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 30), note);

        Assert.Equal(At(Today, 8, 30), saved!.Timestamp);
        Assert.Equal("theirs", saved.Note);
    }

    [Fact]
    public async Task Removing_the_note_is_a_change()
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), "old");
        Receive(shown with { Note = "theirs" });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 0), "");

        Assert.Null(saved!.Note);
    }

    [Fact]
    public async Task Day_and_time_are_never_mixed_from_two_versions()
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), null);
        Receive(shown with { Timestamp = At(Today, 9, 15) });

        var saved = await Service.EditTimestampAsync(shown, Yesterday, new TimeOnly(8, 0), null);

        Assert.Equal(At(Yesterday, 8, 0), saved!.Timestamp);
    }

    [Fact]
    public async Task A_received_time_keeps_its_utc_offset()
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), null);
        var received = new DateTimeOffset(Today, new TimeOnly(9, 15), TimeSpan.FromHours(5));
        Receive(shown with { Timestamp = received });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 0), "mine");

        Assert.True(received.EqualsExact(saved!.Timestamp!.Value));
    }

    [Fact]
    public async Task Saving_activates_a_received_version_which_is_still_inactive()
    {
        var shown = await Seed(8, inactive: true);
        Receive(shown with { Timestamp = At(Today, 8, 10) });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 0), null);

        Assert.False(saved!.IsInactive);
        Assert.Equal(At(Today, 8, 10), saved.Timestamp);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(30, false)]
    public async Task A_received_deactivation_is_only_undone_by_setting_the_time(int minute, bool isInactive)
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), null);
        Receive(shown with { IsInactive = true });

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, minute), "mine");

        Assert.Equal(isInactive, saved!.IsInactive);
        Assert.Equal(At(Today, 8, minute), saved.Timestamp);
        Assert.Equal("mine", saved.Note);
    }

    [Fact]
    public async Task Each_field_of_a_duration_is_merged_on_its_own()
    {
        var shown = await Service.AddDurationAsync(Today, 60, "old");

        Receive(shown with { Date = Yesterday, DurationMinutes = 90, Note = "theirs" });
        var note = await Service.EditDurationAsync(shown, Today, 60, "mine");
        Assert.Equal((Yesterday, 90, "mine"), (note!.Date, note.DurationMinutes, note.Note));

        Receive(note with { Date = Yesterday, DurationMinutes = 45 });
        var minutes = await Service.EditDurationAsync(note, Yesterday, 30, "mine");
        Assert.Equal((Yesterday, 30, "mine"), (minutes!.Date, minutes.DurationMinutes, minutes.Note));

        Receive(minutes with { DurationMinutes = 15, Note = "theirs" });
        var date = await Service.EditDurationAsync(minutes, Today, 30, "mine");
        Assert.Equal((Today, 15, "theirs"), (date!.Date, date.DurationMinutes, date.Note));
    }

    [Fact]
    public async Task Every_version_which_arrives_while_saving_is_merged_again()
    {
        var shown = await Service.AddTimestampAsync(Today, new TimeOnly(8, 0), null);
        var minutes = new Queue<int>([10, 20]);
        Store.BeforeReplace = () =>
        {
            if (minutes.TryDequeue(out var minute))
            {
                Receive(Assert.Single(Store.All) with { Timestamp = At(Today, 9, minute) });
            }
        };

        var saved = await Service.EditTimestampAsync(shown, Today, new TimeOnly(8, 0), "mine");

        Assert.Equal(At(Today, 9, 20), saved!.Timestamp);
        Assert.Equal("mine", saved.Note);
        Assert.Equal(saved, Assert.Single(Store.All));
    }

    [Fact]
    public async Task The_dialog_saves_only_what_was_changed_in_it()
    {
        var shown = await Seed(8);
        var page = Render<DayPage>();
        page.Find(".entry").Click();

        // The refresh of the page must not make the dialog forget which version it has shown.
        Receive(shown with { Timestamp = At(Today, 9, 15) });
        await page.InvokeAsync(Platform.Resume);
        page.WaitForAssertion(() => Assert.Contains("09:15", page.Find(".entry .time").TextContent));

        page.Find("input[name=note]").Change("mine");
        page.Find("dialog form").Submit();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll("dialog")));
        var saved = Assert.Single(Store.All);
        Assert.Equal(At(Today, 9, 15), saved.Timestamp);
        Assert.Equal("mine", saved.Note);
    }

    private static DateTimeOffset At(DateOnly date, int hour, int minute) => new(date, new TimeOnly(hour, minute), TimeSpan.Zero);

    /// <summary>Stores a version of another device, which is newer than the one stored so far.</summary>
    private void Receive(TimeEntry entry) =>
        _ = Store.ApplySyncAsync([], [entry with { ModifiedAt = entry.ModifiedAt.AddMinutes(1) }], Store.State, new SyncState(Guid.NewGuid(), 1));
}
