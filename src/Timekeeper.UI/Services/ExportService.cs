using System.Globalization;
using Microsoft.Extensions.Localization;
using Timekeeper.Core.Export;
using Timekeeper.UI.Platform;
using Timekeeper.UI.Resources;

namespace Timekeeper.UI.Services;

public enum ExportFormat
{
    Excel,
    Csv,
    Json,
}

public sealed class ExportService(EntryService entries, IPlatform platform, TimeProvider time, IStringLocalizer<Texts> texts)
{
    public async Task<string> ExportAsync(DateOnly from, DateOnly to, ExportFormat format)
    {
        var data = await entries.LoadAsync(from, to);
        var export = new ExportData(data.Summary, data.Entries);

        var (extension, contentType, content) = format switch
        {
            ExportFormat.Excel => ("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", XlsxExporter.Export(export, ExcelTexts())),
            ExportFormat.Csv => ("csv", "text/csv;charset=utf-8", CsvExporter.Export(export)),
            _ => ("json", "application/json", JsonExporter.Export(export, time.GetUtcNow())),
        };

        var name = string.Create(CultureInfo.InvariantCulture, $"timekeeper_{from:yyyy-MM-dd}_{to:yyyy-MM-dd}.{extension}");
        await platform.SaveFileAsync(name, contentType, content);
        return name;
    }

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
