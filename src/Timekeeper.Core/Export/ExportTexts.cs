namespace Timekeeper.Core.Export;

/// <summary>Texts of the Excel export, so that the UI can pass localized ones.</summary>
public sealed record ExportTexts
{
    public string DaysSheet { get; init; } = "Days";
    public string EntriesSheet { get; init; } = "Entries";

    public string Date { get; init; } = "Date";
    public string Weekday { get; init; } = "Weekday";
    public string Worked { get; init; } = "Worked (h)";
    public string Target { get; init; } = "Target (h)";
    public string Difference { get; init; } = "Difference (h)";
    public string DifferenceText { get; init; } = "Difference (h:mm)";
    public string Start { get; init; } = "Start";
    public string End { get; init; } = "End";
    public string State { get; init; } = "State";
    public string Total { get; init; } = "Total";

    public string Kind { get; init; } = "Kind";
    public string Time { get; init; } = "Time";
    public string Duration { get; init; } = "Duration (h)";
    public string Note { get; init; } = "Note";
    public string Id { get; init; } = "ID";

    public string StateComplete { get; init; } = "Complete";
    public string StateRunning { get; init; } = "Running";
    public string StateIncomplete { get; init; } = "Incomplete";

    public string KindTimestamp { get; init; } = "Timestamp";
    public string KindInactive { get; init; } = "Timestamp (inactive)";
    public string KindDuration { get; init; } = "Duration";
}
