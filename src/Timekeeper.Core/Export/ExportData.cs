using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;

namespace Timekeeper.Core.Export;

/// <param name="Period">Calculated days of the exported period.</param>
/// <param name="Entries">Entries of that period; tombstones are not exported.</param>
public sealed record ExportData(PeriodSummary Period, IReadOnlyList<TimeEntry> Entries)
{
    internal IEnumerable<TimeEntry> ExportedEntries() => Entries
        .Where(e => !e.IsDeleted)
        .OrderBy(e => e.Date)
        .ThenBy(e => e.Kind)
        .ThenBy(e => e.Timestamp?.UtcDateTime)
        .ThenBy(e => e.Id);
}
