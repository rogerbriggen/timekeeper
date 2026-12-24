using System.Globalization;
using System.Text;
using Timekeeper.Core.Model;

namespace Timekeeper.Core.Export;

/// <summary>Raw entries as CSV (RFC 4180 with ';' as separator).</summary>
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
                entry.Note,
                entry.ModifiedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                entry.IsInactive ? "true" : "false",
            ];
            csv.AppendJoin(';', fields.Select(Escape)).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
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
