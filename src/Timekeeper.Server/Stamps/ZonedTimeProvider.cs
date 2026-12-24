namespace Timekeeper.Server.Stamps;

/// <summary>The given clock, with the configured time zone as local zone.</summary>
public sealed class ZonedTimeProvider(TimeProvider clock, TimeZoneInfo zone) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();
}
