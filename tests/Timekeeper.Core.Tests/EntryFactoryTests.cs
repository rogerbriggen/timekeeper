using Timekeeper.Core.Model;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class EntryFactoryTests
{
    private readonly FakeTime _clock = Clock();
    private readonly EntryFactory _factory;

    public EntryFactoryTests() => _factory = new EntryFactory(_clock);

    [Fact]
    public void NewTimestampIsLocalTimeCutToTheMinute()
    {
        var entry = _factory.NewTimestamp("  start  ");

        Assert.Equal(new DateTimeOffset(2026, 12, 24, 14, 30, 0, TimeSpan.FromHours(1)), entry.Timestamp);
        Assert.Equal(TimeSpan.FromHours(1), entry.Timestamp!.Value.Offset);
        Assert.Equal(Today, entry.Date);
        Assert.Equal("start", entry.Note);
        Assert.Equal(TimeSpan.Zero, entry.ModifiedAt.Offset);
        Assert.Equal(0, entry.ModifiedAt.Ticks % TimeSpan.TicksPerMillisecond);
        Assert.Equal(7, entry.Id.Version);
        Assert.True(TimeEntryValidator.IsValid(entry));
    }

    [Theory]
    [InlineData(3, 29, 1, 30, 1, 30, 1)] // before the gap
    [InlineData(3, 29, 2, 30, 3, 30, 2)] // in the gap: shifted forward
    [InlineData(3, 29, 3, 30, 3, 30, 2)]
    [InlineData(10, 25, 2, 30, 2, 30, 1)] // ambiguous: standard time
    [InlineData(10, 25, 1, 30, 1, 30, 2)]
    public void NewTimestampHandlesDaylightSaving(int month, int day, int hour, int minute, int expectedHour, int expectedMinute, int offsetHours)
    {
        var date = new DateOnly(2026, month, day);

        var entry = _factory.NewTimestamp(date, new TimeOnly(hour, minute));

        Assert.Equal(date, entry.Date);
        Assert.Equal(new TimeSpan(expectedHour, expectedMinute, 0), entry.Timestamp!.Value.TimeOfDay);
        Assert.Equal(TimeSpan.FromHours(offsetHours), entry.Timestamp.Value.Offset);
    }

    [Fact]
    public void CurrentAmbiguousTimeKeepsItsRealOffsetAlsoWhenEdited()
    {
        _clock.Now = new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero);
        var entry = _factory.NewTimestamp();
        Assert.Equal(TimeSpan.FromHours(2), entry.Timestamp!.Value.Offset);

        var edited = _factory.EditTimestamp(entry, entry.Date, new TimeOnly(2, 30), "note");
        Assert.Equal(TimeSpan.FromHours(2), edited.Timestamp!.Value.Offset);

        var moved = _factory.EditTimestamp(entry, entry.Date, new TimeOnly(2, 31), null);
        Assert.Equal(TimeSpan.FromHours(1), moved.Timestamp!.Value.Offset);
    }

    [Fact]
    public void ModifiedAtIsAlwaysNewerThanTheReplacedVersion()
    {
        var entry = _factory.NewDuration(Today, 30);

        var sameInstant = _factory.EditDuration(entry, Today, -30, null);
        Assert.Equal(entry.ModifiedAt.AddMilliseconds(1), sameInstant.ModifiedAt);

        var future = entry with { ModifiedAt = entry.ModifiedAt.AddDays(1) };
        Assert.Equal(future.ModifiedAt.AddMilliseconds(1), _factory.Delete(future).ModifiedAt);

        _clock.Now = DefaultNow.AddHours(1);
        var deleted = _factory.Delete(entry);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(entry.ModifiedAt.AddHours(1), deleted.ModifiedAt);
        Assert.False(_factory.Restore(deleted).IsDeleted);
        Assert.Equal(entry.Id, deleted.Id);
    }

    [Fact]
    public void AnInactiveTimestampBecomesActiveByActivatingOrEditing()
    {
        var factory = new EntryFactory(Clock());
        var inactive = factory.NewTimestamp(Today, new TimeOnly(8, 3), "geofence", inactive: true);
        Assert.True(inactive.IsInactive);
        Assert.True(TimeEntryValidator.IsValid(inactive));

        var activated = factory.SetInactive(inactive, false);
        Assert.False(activated.IsInactive);
        Assert.Equal(inactive.Timestamp, activated.Timestamp);
        Assert.True(activated.ModifiedAt > inactive.ModifiedAt);

        var edited = factory.EditTimestamp(inactive, Today, new TimeOnly(8, 0), null);
        Assert.False(edited.IsInactive);
        Assert.Equal(0, edited.Timestamp!.Value.Minute);

        Assert.True(factory.Restore(factory.Delete(inactive)).IsInactive);
        Assert.False(TimeEntryValidator.IsValid(factory.NewDuration(Today, 30) with { IsInactive = true }));
    }

    [Fact]
    public void InvalidInputIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _factory.NewDuration(Today, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _factory.NewDuration(Today, 24 * 60 + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _factory.NewDuration(Today, int.MinValue));
        Assert.Throws<ArgumentException>(() => _factory.NewTimestamp(new string('x', 501)));
        Assert.Throws<ArgumentException>(() => _factory.EditDuration(_factory.NewTimestamp(), Today, 1, null));
        Assert.Null(_factory.NewTimestamp("   ").Note);
        Assert.Equal(500, _factory.NewTimestamp(" " + new string('x', 500) + " ").Note!.Length);
    }

    [Fact]
    public void ValidatorRejectsInconsistentEntries()
    {
        var stamp = At(Today, 8);
        var duration = Amount(Today, -30);
        Assert.True(TimeEntryValidator.IsValid(stamp));
        Assert.True(TimeEntryValidator.IsValid(duration));

        TimeEntry[] invalid =
        [
            stamp with { Id = Guid.Empty },
            stamp with { Kind = (EntryKind)7 },
            stamp with { Timestamp = null },
            stamp with { DurationMinutes = 1 },
            stamp with { Timestamp = stamp.Timestamp!.Value.AddSeconds(1) },
            stamp with { Date = Today.AddDays(1) },
            stamp with { Note = new string('x', 501) },
            stamp with { ModifiedAt = stamp.ModifiedAt.ToOffset(TimeSpan.FromHours(1)) },
            duration with { Timestamp = stamp.Timestamp },
            duration with { DurationMinutes = null },
            duration with { DurationMinutes = 0 },
            duration with { DurationMinutes = int.MinValue },
            duration with { DurationMinutes = 1441 },
        ];
        Assert.All(invalid, e => Assert.False(TimeEntryValidator.IsValid(e)));
    }
}
