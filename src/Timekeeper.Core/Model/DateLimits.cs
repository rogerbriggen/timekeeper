namespace Timekeeper.Core.Model;

/// <summary>
/// The days which can be recorded and opened. The app and the server share them, because the app could neither show nor
/// delete an entry outside, and it would shift the first recorded day.
/// </summary>
public static class DateLimits
{
    // Far enough from the ends of the calendar that arithmetic on an allowed date cannot overflow.
    public const int MinYear = 1900;
    public const int MaxYear = 2200;

    public static bool Contains(DateOnly date) => date.Year is >= MinYear and <= MaxYear;
}
