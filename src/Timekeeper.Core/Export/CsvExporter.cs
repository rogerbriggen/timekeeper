using System.Globalization;
using System.Text;
using Timekeeper.Core.Model;

namespace Timekeeper.Core.Export;

/// <summary>
/// Raw entries as CSV (RFC 4180 with ';' as separator). The note is the only field which can differ from the entry,
/// see <see cref="NeutralizeFormula"/>; the JSON export contains it unchanged.
/// </summary>
public static class CsvExporter
{
    public static byte[] Export(ExportData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var csv = new StringBuilder("id;kind;date;time;utcOffset;durationMinutes;note;modifiedAt;inactive\r\n");
        foreach (var entry in data.ExportedEntries())
        {
            string?[] fields =
            [
                entry.Id.ToString(),
                entry.Kind == EntryKind.Timestamp ? nameof(EntryKind.Timestamp) : nameof(EntryKind.Duration),
                entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                entry.Timestamp?.ToString("HH:mm", CultureInfo.InvariantCulture),
                entry.Timestamp?.ToString("zzz", CultureInfo.InvariantCulture),
                entry.DurationMinutes?.ToString(CultureInfo.InvariantCulture),
                NeutralizeFormula(entry.Note),
                entry.ModifiedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                entry.IsInactive ? "true" : "false",
            ];
            csv.AppendJoin(';', fields.Select(Escape)).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>
    /// Puts an apostrophe before a note which a spreadsheet could run as a formula. Quoting does not prevent that, and a
    /// note can come from a foreign link. The other fields are generated here and must stay readable as numbers.
    /// </summary>
    private static string? NeutralizeFormula(string? note)
    {
        if (string.IsNullOrEmpty(note))
        {
            return note;
        }

        // Spreadsheets can skip leading white space, and treat the full-width forms like the ASCII characters.
        var start = note.AsSpan().TrimStart();
        var isRisky = note[0] is '\t' or '\r' or '\n'
            || (!start.IsEmpty && start[0] is '=' or '+' or '-' or '@' or '\uff1d' or '\uff0b' or '\uff0d' or '\uff20');
        return isRisky ? "'" + note : note;
    }

    private static string Escape(string? field)
    {
        if (field is null)
        {
            return "";
        }

        return field.AsSpan().IndexOfAny(";\"\r\n") < 0
            ? field
            : $"\"{field.Replace("\"", "\"\"")}\"";
    }
}
