using Timekeeper.Core.Model;

namespace Timekeeper.UI.Services;

public enum AddError
{
    InvalidDate,
    InvalidTime,
    DateWithoutTime,
    NoteTooLong,
    InvalidInactive,
}

/// <summary>The parameters of the /add link. No time means now.</summary>
public sealed record AddRequest(DateOnly? Date, TimeOnly? Time, string? Note, bool Inactive)
{
    public static AddError? TryParse(string? date, string? time, string? note, string? inactive, DateOnly today, out AddRequest? request)
    {
        request = null;
        DateOnly? day = null;
        TimeOnly? at = null;

        if (!string.IsNullOrEmpty(date))
        {
            if (!Format.TryParseDate(date, out var parsed))
            {
                return AddError.InvalidDate;
            }

            day = parsed;
        }

        if (!string.IsNullOrEmpty(time))
        {
            if (!Format.TryParseTime(time, out var parsed))
            {
                return AddError.InvalidTime;
            }

            at = parsed;
            day ??= today;
        }
        else if (day is not null)
        {
            return AddError.DateWithoutTime;
        }

        if (note?.Trim().Length > TimeEntry.MaxNoteLength)
        {
            return AddError.NoteTooLong;
        }

        // Only a missing parameter means active: a mistake must not turn into a timestamp which counts.
        bool? isInactive = inactive?.ToLowerInvariant() switch
        {
            null or "false" or "0" => false,
            "true" or "1" => true,
            _ => null,
        };
        if (isInactive is null)
        {
            return AddError.InvalidInactive;
        }

        request = new AddRequest(day, at, note, isInactive.Value);
        return null;
    }
}
