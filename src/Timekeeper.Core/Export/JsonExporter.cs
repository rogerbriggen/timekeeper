using System.Text.Json;
using System.Text.Json.Serialization;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.Core.Export;

/// <summary>Layout of the JSON export.</summary>
public sealed record JsonExportDocument(
    int FormatVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ExportedAt,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<TimeEntry> Entries);

public static class JsonExporter
{
    public const int FormatVersion = 1;

    public static byte[] Export(ExportData data, DateTimeOffset? exportedAt = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var document = new JsonExportDocument(
            FormatVersion, exportedAt, data.Period.From, data.Period.To, [.. data.ExportedEntries()]);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            JsonSerializer.Serialize(writer, document, CoreJsonContext.Default.JsonExportDocument);
        }

        return stream.ToArray();
    }
}
