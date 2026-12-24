using Timekeeper.Core.Model;

namespace Timekeeper.Core.Tests;

internal sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

    public DateTimeOffset Now { get; set; } = now;

    public override TimeZoneInfo LocalTimeZone => Zurich;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
}

internal static class TestData
{
    /// <summary>Thursday, 2026-12-24 14:30:45.1234567 in Zurich.</summary>
    public static readonly DateTimeOffset DefaultNow =
        new DateTimeOffset(2026, 12, 24, 14, 30, 45, TimeSpan.FromHours(1)).AddTicks(1_234_567);

    public static readonly DateOnly Today = new(2026, 12, 24);

    public static FakeTime Clock() => new(DefaultNow);

    public static TimeEntry At(DateOnly date, int hour, int minute = 0, string? note = null) =>
        new EntryFactory(Clock()).NewTimestamp(date, new TimeOnly(hour, minute), note);

    public static TimeEntry Amount(DateOnly date, int minutes, string? note = null) =>
        new EntryFactory(Clock()).NewDuration(date, minutes, note);
}
