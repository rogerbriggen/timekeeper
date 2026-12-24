using Timekeeper.Core.Model;

namespace Timekeeper.UI.Services;

public enum AddError
{
    InvalidDate,
    InvalidTime,
    DateWithoutTime,
    NoteTooLong,
}

/// <summary>The parameters of the /add link. No time means now.</summary>
public sealed record AddRequest(DateOnly? Date, TimeOnly? Time, string? Note)
{
    public static AddError? TryParse(string? date, string? time, string? note, DateOnly today, out AddRequest? request)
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

        request = new AddRequest(day, at, note);
        return null;
    }
}
