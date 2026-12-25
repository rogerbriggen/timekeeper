using System.Globalization;
using Microsoft.Extensions.Localization;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Export;
using Timekeeper.UI.Platform;
using Timekeeper.UI.Resources;

namespace Timekeeper.UI.Services;

public enum ExportFormat
{
    Excel,
    Pdf,
    Csv,
    Json,
}

public sealed class ExportService(EntryService entries, IPlatform platform, TimeProvider time, IStringLocalizer<Texts> texts)
{
    /// <summary>Returns the name of the file, or null if the user has cancelled.</summary>
    public async Task<string?> ExportAsync(DateOnly from, DateOnly to, ExportFormat format)
    {
        var data = await entries.LoadAsync(from, to);
        var export = new ExportData(data.Summary, data.Entries);

        var (extension, contentType, content) = format switch
        {
            ExportFormat.Excel => ("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", XlsxExporter.Export(export, ExcelTexts())),
            ExportFormat.Pdf => ("pdf", "application/pdf", PdfExporter.Export(export, ReportTexts(from, to), CultureInfo.CurrentCulture, time.GetLocalNow())),
            ExportFormat.Csv => ("csv", "text/csv;charset=utf-8", CsvExporter.Export(export)),
            _ => ("json", "application/json", JsonExporter.Export(export, time.GetUtcNow())),
        };

        var name = string.Create(CultureInfo.InvariantCulture, $"timekeeper_{from:yyyy-MM-dd}_{to:yyyy-MM-dd}.{extension}");
        return await platform.SaveFileAsync(name, contentType, content) ? name : null;
    }

    private PdfTexts ReportTexts(DateOnly from, DateOnly to) => new()
    {
        Title = (from, to) == Periods.Month(from)
            ? texts["PdfTitle", Format.Month(from)]
            : from == to ? texts["PdfTitle", Format.ShortDate(from)]
            : texts["PdfTitleRange", Format.ShortDate(from), Format.ShortDate(to)],
        Date = texts["Date"],
        Times = texts["PdfTimes"],
        Note = texts["Note"],
        Worked = texts["Worked"],
        Target = texts["Target"],
        Difference = texts["Difference"],
        Total = texts["Total"],
        StateRunning = texts["StateRunning"],
        StateIncomplete = texts["StateIncomplete"],
        // The exporter fills in the placeholders.
        Page = texts["PdfPage"],
        Created = texts["PdfCreated"],
        InactiveOmitted = texts["PdfInactiveOmitted"],
    };

    private ExportTexts ExcelTexts() => new()
    {
        DaysSheet = texts["XlsxDaysSheet"],
        EntriesSheet = texts["XlsxEntriesSheet"],
        Date = texts["Date"],
        Weekday = texts["XlsxWeekday"],
        Worked = texts["XlsxWorked"],
        Target = texts["XlsxTarget"],
        Difference = texts["XlsxDifference"],
        DifferenceText = texts["XlsxDifferenceText"],
        Start = texts["XlsxStart"],
        End = texts["XlsxEnd"],
        State = texts["State"],
        Total = texts["Total"],
        Kind = texts["XlsxKind"],
        Time = texts["Time"],
        Duration = texts["XlsxDuration"],
        Note = texts["Note"],
        Id = texts["XlsxId"],
        StateComplete = texts["StateComplete"],
        StateRunning = texts["StateRunning"],
        StateIncomplete = texts["StateIncomplete"],
        KindTimestamp = texts["KindTimestamp"],
        KindDuration = texts["KindDuration"],
        KindInactive = texts["KindInactive"],
    };
}
