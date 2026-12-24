using System.Globalization;
using System.Text.RegularExpressions;

namespace Timekeeper.Core.Calculation;

/// <summary>Culture independent text form of durations in minutes.</summary>
public static partial class DurationFormat
{
    private const int MaxInputLength = 32;

    public static string Format(int minutes, bool showPlus = false)
    {
        var absolute = Math.Abs((long)minutes);
        var sign = minutes < 0 ? "-" : showPlus && minutes > 0 ? "+" : "";
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{absolute / 60}:{absolute % 60:00}");
    }

    /// <summary>Accepts for example "1:30", "-0:30", "1.5", "1,5", "8", "8h", "1h 30m" and "30m".</summary>
    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > MaxInputLength)
        {
            return false;
        }

        var negative = value[0] is '-' or '\u2212';
        if (negative || value[0] == '+')
        {
            value = value[1..].TrimStart();
        }

        var match = Pattern().Match(value);
        if (!match.Success
            || !TryRead(match.Groups["h"], out var hours)
            || !TryRead(match.Groups["m"], out var rest))
        {
            return false;
        }

        // Both parts are limited first, so that the arithmetic cannot overflow.
        if (hours > int.MaxValue || rest > int.MaxValue)
        {
            return false;
        }

        var total = Math.Round((hours * 60) + rest, MidpointRounding.AwayFromZero);
        if (total > int.MaxValue)
        {
            return false;
        }

        minutes = negative ? -(int)total : (int)total;
        return true;
    }

    private static bool TryRead(Group group, out decimal number)
    {
        number = 0;
        return !group.Success
            || decimal.TryParse(group.Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number);
    }

    [GeneratedRegex(
        @"^(?:(?<h>[0-9]+):(?<m>[0-5][0-9])|(?<h>[0-9]+(?:[.,][0-9]+)?)(?:\s*h)?|(?<h>[0-9]+)\s*h\s*(?<m>[0-5]?[0-9])(?:\s*m)?|(?<m>[0-9]+)\s*m)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
