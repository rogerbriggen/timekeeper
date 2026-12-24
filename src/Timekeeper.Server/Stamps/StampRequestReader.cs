using System.Text.Json;
using Timekeeper.Core.Sync;

namespace Timekeeper.Server.Stamps;

/// <summary>
/// Reads the optional body regardless of the content type, because tools like iPhone Shortcuts
/// do not always send a matching one.
/// </summary>
public static class StampRequestReader
{
    /// <exception cref="JsonException">The body is not a valid request.</exception>
    public static async Task<StampRequest> ReadAsync(Stream body, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await body.CopyToAsync(buffer, ct);

        ReadOnlyMemory<byte> json = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        if (json.Span.StartsWith("\uFEFF"u8))
        {
            json = json[3..];
        }

        if (json.Span.Trim(" \t\r\n"u8).IsEmpty)
        {
            return new StampRequest(null, null);
        }

        var request = JsonSerializer.Deserialize(json.Span, CoreJsonContext.Default.StampRequest)
            ?? new StampRequest(null, null);
        if (request.Time is not null)
        {
            RequireOffset(json);
        }

        return request;
    }

    // Without an offset the parser would silently assume the time zone of the machine.
    private static void RequireOffset(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name.Equals("time", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String
                && !HasOffset(property.Value.GetString()!))
            {
                throw new JsonException("The time needs a UTC offset.");
            }
        }
    }

    private static bool HasOffset(string time)
    {
        var start = time.IndexOf('T');
        return start >= 0 && time.AsSpan(start).IndexOfAny('Z', '+', '-') >= 0;
    }
}
