using Microsoft.Extensions.Options;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Data;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Stamps;

public sealed class StampService(UserDataWriter writer, TimeProvider clock, IOptions<TimekeeperOptions> options)
{
    /// <exception cref="ArgumentException">The note or the time is invalid.</exception>
    public async Task<TimeEntry> AddAsync(string userId, StampRequest request, CancellationToken ct)
    {
        var entry = Create(request);
        return await writer.ExecuteAsync(userId, (db, user) =>
        {
            var row = new EntryRow { UserId = user.UserId, Id = entry.Id };
            row.Apply(entry, ++user.LastRevision);
            db.Entries.Add(row);
            return Task.FromResult(entry);
        }, ct);
    }

    private TimeEntry Create(StampRequest request)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        var entry = new EntryFactory(new ZonedTimeProvider(clock, zone)).NewTimestamp(request.Note, request.Inactive);

        // The factory cannot take over a given offset, so the time is replaced afterwards.
        if (request.Time is { } time)
        {
            var timestamp = time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));
            entry = entry with { Date = DateOnly.FromDateTime(timestamp.DateTime), Timestamp = timestamp };
        }

        return TimeEntryValidator.IsValid(entry) && DateLimits.Contains(entry.Date) ? entry : throw new ArgumentException("The entry is invalid.");
    }
}
