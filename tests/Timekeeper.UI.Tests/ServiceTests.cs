using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class EntryServiceTests : AppContextBase
{
    [Fact]
    public async Task Add_edit_delete_and_restore_keep_the_entry_and_report_each_change()
    {
        var service = Get<EntryService>();
        var changes = 0;
        service.Changed += () => changes++;

        var added = await service.AddTimestampAsync(Today, new TimeOnly(8, 0), "start");
        var edited = await service.EditTimestampAsync(added.Id, Today, new TimeOnly(8, 30), null);
        var deleted = await service.DeleteAsync(added.Id);
        var afterDelete = Store.Active.Count;
        var restored = await service.RestoreAsync(added.Id);

        Assert.Equal(30, edited!.Timestamp!.Value.Minute);
        Assert.True(deleted!.IsDeleted);
        Assert.Equal(0, afterDelete);
        Assert.False(restored!.IsDeleted);
        Assert.True(restored.ModifiedAt > deleted.ModifiedAt && deleted.ModifiedAt > edited.ModifiedAt);
        Assert.Equal(4, changes);
        Assert.Single(Store.All);
    }

    [Fact]
    public async Task An_edit_racing_with_sync_is_based_on_the_received_version()
    {
        var service = Get<EntryService>();
        var added = await service.AddTimestampAsync(Today, new TimeOnly(8, 0), null);
        var received = added with { Note = "other device", ModifiedAt = added.ModifiedAt.AddHours(1) };
        Store.BeforeReplace = () =>
        {
            Store.BeforeReplace = null;
            _ = Store.ApplySyncAsync([], [received], new(Guid.NewGuid(), 1));
        };

        var edited = await service.EditTimestampAsync(added.Id, Today, new TimeOnly(9, 0), "mine");

        Assert.True(edited!.ModifiedAt > received.ModifiedAt);
        Assert.Equal(edited, Assert.Single(Store.All));
    }

    [Fact]
    public async Task A_deleted_or_unknown_entry_cannot_be_changed()
    {
        var service = Get<EntryService>();
        var added = await service.AddDurationAsync(Today, -30, null);
        await service.DeleteAsync(added.Id);

        Assert.Null(await service.EditDurationAsync(added.Id, Today, 60, null));
        Assert.Null(await service.DeleteAsync(added.Id));
        Assert.Null(await service.RestoreAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Several_changes_in_a_row_lead_to_one_sync()
    {
        EnableSync();
        var service = Get<EntryService>();

        await service.StampNowAsync();
        await service.AddDurationAsync(Today, 60, null);
        Assert.Equal(0, Backend.Requests);

        await WaitForSync(() => Time.Advance(SyncService.Debounce));

        Assert.Equal(1, Backend.Requests);
    }
}

public sealed class SyncServiceTests : AppContextBase
{
    [Fact]
    public async Task An_unreachable_backend_is_a_state_and_not_an_exception()
    {
        EnableSync();
        Backend.Unreachable = true;
        var sync = Get<SyncService>();

        await sync.SyncNowAsync();

        Assert.Equal(SyncStatus.Offline, sync.LastResult!.Status);
        Assert.False(sync.IsRunning);
        Assert.Null(sync.LastSuccess);
    }

    [Fact]
    public async Task A_broken_store_is_reported_and_the_next_run_recovers()
    {
        EnableSync();
        var sync = Get<SyncService>();
        Store.Fails = true;

        await sync.SyncNowAsync();
        Assert.True(sync.HasFailed);
        Assert.False(sync.IsRunning);

        Store.Fails = false;
        await sync.SyncNowAsync();
        Assert.False(sync.HasFailed);
        Assert.Equal(Time.GetUtcNow(), sync.LastSuccess);
    }

    [Fact]
    public async Task Nothing_is_sent_while_sync_is_disabled()
    {
        var sync = Get<SyncService>();

        await sync.SyncNowAsync();

        Assert.Equal(0, Backend.Requests);
        Assert.Equal(SyncStatus.NotConfigured, sync.LastResult!.Status);
    }

    [Fact]
    public async Task Resuming_syncs_again_and_received_entries_are_announced()
    {
        EnableSync();
        var sync = Get<SyncService>();
        var announced = 0;
        sync.Changed += () => announced++;
        await WaitForSync(sync.Start);
        Assert.Equal(0, announced);

        Backend.Changes.Add(Get<EntryFactory>().NewTimestamp());
        await WaitForSync(Platform.Resume);

        Assert.Equal(2, Backend.Requests);
        Assert.Equal(1, announced);
        Assert.Single(Store.Active);
    }
}

public sealed class ExportServiceTests : AppContextBase
{
    [Theory]
    [InlineData(ExportFormat.Excel, "timekeeper_2026-12-01_2026-12-31.xlsx")]
    [InlineData(ExportFormat.Pdf, "timekeeper_2026-12-01_2026-12-31.pdf")]
    [InlineData(ExportFormat.Csv, "timekeeper_2026-12-01_2026-12-31.csv")]
    [InlineData(ExportFormat.Json, "timekeeper_2026-12-01_2026-12-31.json")]
    public async Task The_file_is_named_after_the_range(ExportFormat format, string expected)
    {
        await Seed(8);

        await Get<ExportService>().ExportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), format);

        Assert.Equal(expected, Assert.Single(Platform.SavedFiles));
    }
}

public sealed class SettingsServiceTests : AppContextBase
{
    [Fact]
    public async Task Overlapping_changes_do_not_undo_each_other()
    {
        var service = Get<SettingsService>();
        Store.SlowSettings = true;

        await Task.WhenAll(
            service.UpdateAsync(s => s with { Language = "de" }),
            service.UpdateAsync(s => s with { Work = s.Work with { WorkdayMinutes = 504 } }));

        Assert.Equal("de", Store.Settings.Language);
        Assert.Equal(504, Store.Settings.Work.WorkdayMinutes);
    }

    [Fact]
    public async Task A_change_keeps_what_another_tab_has_saved_in_the_meantime()
    {
        var service = Get<SettingsService>();
        await service.GetAsync();
        Store.Settings = Store.Settings with { Language = "de" };

        await service.UpdateAsync(s => s with { Work = s.Work with { WorkdayMinutes = 504 } });

        Assert.Equal("de", Store.Settings.Language);
        Assert.Equal(504, Store.Settings.Work.WorkdayMinutes);
    }
}
