using System.Globalization;
using Timekeeper.Core.Model;

namespace Timekeeper.UI.Services;

/// <summary>Text forms of dates and times in the current culture, and the date form used in addresses.</summary>
public static class Format
{
    // Keeps arithmetic on dates from the address bar away from the ends of the calendar.
    private const int MinYear = 1900;
    private const int MaxYear = 2200;

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        && date.Year is >= MinYear and <= MaxYear;

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string Time(TimeEntry entry) =>
        entry.Timestamp is { } t ? TimeOnly.FromDateTime(t.DateTime).ToString("t", CultureInfo.CurrentCulture) : "";

    public static string LongDate(DateOnly date) => date.ToString("D", CultureInfo.CurrentCulture);

    public static string ShortDate(DateOnly date) => date.ToString("d", CultureInfo.CurrentCulture);

    public static string Weekday(DateOnly date) => date.ToString("ddd", CultureInfo.CurrentCulture);

    public static string Month(DateOnly date) => date.ToString("Y", CultureInfo.CurrentCulture);
}
