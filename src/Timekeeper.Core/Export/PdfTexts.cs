namespace Timekeeper.Core.Export;

/// <summary>Texts of the PDF export, so that the UI can pass localized ones.</summary>
public sealed record PdfTexts
{
    /// <summary>Heading including the period, for example "Working time December 2026".</summary>
    public string Title { get; init; } = "Working time";

    public string Date { get; init; } = "Date";
    public string Times { get; init; } = "Times";
    public string Note { get; init; } = "Note";
    public string Worked { get; init; } = "Worked";
    public string Target { get; init; } = "Target";
    public string Difference { get; init; } = "Difference";
    public string Total { get; init; } = "Total";
    public string StateRunning { get; init; } = "Running";
    public string StateIncomplete { get; init; } = "Incomplete";

    /// <summary>{0} is the page number, {1} the number of pages.</summary>
    public string Page { get; init; } = "Page {0} of {1}";

    /// <summary>{0} is the date and time.</summary>
    public string Created { get; init; } = "Created on {0}";

    /// <summary>{0} is the number of timestamps.</summary>
    public string InactiveOmitted { get; init; } = "Inactive timestamps not included: {0}";
}
