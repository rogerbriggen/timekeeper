using System.Text.Json;
using System.Text.Json.Serialization;
using Timekeeper.Core.Export;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.Core.Sync;

/// <summary>Source generated JSON metadata; reflection based serialization does not survive trimming.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SyncRequest))]
[JsonSerializable(typeof(SyncResponse))]
[JsonSerializable(typeof(StampRequest))]
[JsonSerializable(typeof(SessionInfo))]
[JsonSerializable(typeof(TimeEntry))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(SyncState))]
[JsonSerializable(typeof(StoredEntry))]
[JsonSerializable(typeof(List<TimeEntry>))]
[JsonSerializable(typeof(IReadOnlyList<TimeEntry>))]
[JsonSerializable(typeof(List<StoredEntry>))]
[JsonSerializable(typeof(JsonExportDocument))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
