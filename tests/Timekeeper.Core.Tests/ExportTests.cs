using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Export;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class ExportTests
{
    private const string Note = "a;b \"c\" <d> & \u00e4\ud83d\ude00\nnext";

    private static ExportData Data()
    {
        var from = new DateOnly(2026, 12, 22);
        TimeEntry[] entries =
        [
            At(from, 8), At(from, 12, 30, Note + "\u0001\ud800"),
            Amount(from.AddDays(1), -30),
            At(Today, 13),
            Amount(from, 60) with { IsDeleted = true },
        ];
        var period = new WorkCalculator(Clock()).SummarizePeriod(from, Today, entries, new WorkSettings(), from);
        return new ExportData(period, entries);
    }

    [Fact]
    public void XlsxIsValidAndContainsTheValues()
    {
        using var stream = new MemoryStream(XlsxExporter.Export(Data(), new ExportTexts()));
        using var document = SpreadsheetDocument.Open(stream, false);

        Assert.Empty(new OpenXmlValidator().Validate(document));
        var workbook = document.WorkbookPart!;
        Assert.Equal(["Days", "Entries"], workbook.Workbook!.Descendants<Sheet>().Select(s => s.Name!.Value));

        var days = Cells(workbook, "rId1");
        Assert.Equal("Date", days["A1"].InnerText);
        Assert.Equal(new DateTime(2026, 12, 22), DateTime.FromOADate(Number(days["A2"])));
        Assert.Equal(Number(days["A2"]), Number(days["B2"]));
        Assert.Equal(4.5, Number(days["C2"]));
        Assert.Equal(8, Number(days["D2"]));
        Assert.Equal(-3.5, Number(days["E2"]));
        Assert.Equal("-3:30", days["F2"].InnerText);
        Assert.Equal(8.0 / 24, Number(days["G2"]), 10);
        Assert.Equal(12.5 / 24, Number(days["H2"]), 10);
        Assert.Equal("Complete", days["I2"].InnerText);
        Assert.Equal("Running", days["I4"].InnerText);
        Assert.False(days.ContainsKey("H4"));

        Assert.Equal("Total", days["A6"].InnerText);
        Assert.Equal("SUM(C2:C4)", days["C6"].CellFormula!.Text);
        Assert.Equal(5.5, Number(days["C6"]));
        Assert.Equal(24, Number(days["D6"]));
        Assert.Equal(-18.5, Number(days["E6"]));

        var entries = Cells(workbook, "rId2");
        Assert.Equal(5, entries.Keys.Count(k => k.StartsWith('A')));
        Assert.Equal(Note, entries["E3"].InnerText);
        Assert.Equal(-0.5, Number(entries["D4"]));
    }

    [Fact]
    public void XlsxSheetNamesFollowExcelRules()
    {
        var texts = new ExportTexts { DaysSheet = "'Tage/[2026]: *?\\ and a very long name", EntriesSheet = "History" };

        using var stream = new MemoryStream(XlsxExporter.Export(Data(), texts));
        using var document = SpreadsheetDocument.Open(stream, false);

        Assert.Empty(new OpenXmlValidator().Validate(document));
        var names = document.WorkbookPart!.Workbook!.Descendants<Sheet>().Select(s => s.Name!.Value!).ToList();
        Assert.Equal("Tage2026  and a very long name", names[0]);
        Assert.Equal("Entries", names[1]);

        using var same = new MemoryStream(XlsxExporter.Export(Data(), new ExportTexts { DaysSheet = "x", EntriesSheet = "X" }));
        using var other = SpreadsheetDocument.Open(same, false);
        Assert.Equal(["x", "X 2"], other.WorkbookPart!.Workbook!.Descendants<Sheet>().Select(s => s.Name!.Value));
    }

    [Fact]
    public void CsvContainsRawEntriesWithoutTombstones()
    {
        var data = Data();

        var bytes = CsvExporter.Export(data);

        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("id;kind;date;time;utcOffset;durationMinutes;note;modifiedAt;inactive", lines[0]);
        Assert.Equal(5, lines.Length);
        var first = data.Entries[0];
        Assert.Equal($"{first.Id};Timestamp;2026-12-22;08:00;+01:00;;;2026-12-24T13:30:45.123Z;false", lines[1]);
        Assert.Contains(";\"a;b \"\"c\"\" <d> & \u00e4", lines[2]);
        Assert.Contains(";Duration;2026-12-23;;;-30;;", lines[3]);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-30", "'-30")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\t=1+1", "'\t=1+1")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "\"'\rx\"")]
    [InlineData("\nx", "\"'\nx\"")]
    [InlineData("  =1+1", "'  =1+1")]
    [InlineData("\uff1d1+1", "'\uff1d1+1")]
    [InlineData("=HYPERLINK(\"http://x\";\"y\")", "\"'=HYPERLINK(\"\"http://x\"\";\"\"y\"\")\"")]
    [InlineData("a=1+1", "a=1+1")]
    [InlineData("in-office @home", "in-office @home")]
    [InlineData("'quoted'", "'quoted'")]
    [InlineData(" ", " ")]
    [InlineData("", "")]
    public void CsvNotesAreNeverFormulas(string note, string expected)
    {
        // Set directly, because synced entries do not pass through the trimming of EntryFactory.
        var entry = Amount(Today, -30) with { Note = note };

        Assert.Equal(
            $"{entry.Id};Duration;2026-12-24;;;-30;{expected};2026-12-24T13:30:45.123Z;false\r\n",
            CsvRows(entry));
    }

    [Fact]
    public void CsvNeutralizesOnlyTheNote()
    {
        var east = At(Today, 8, 0, "=1+1");
        var west = east with { Timestamp = new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.FromHours(-5)) };

        Assert.Equal($"{east.Id};Timestamp;2026-12-24;08:00;+01:00;;'=1+1;2026-12-24T13:30:45.123Z;false\r\n", CsvRows(east));
        Assert.Equal($"{west.Id};Timestamp;2026-12-24;08:00;-05:00;;'=1+1;2026-12-24T13:30:45.123Z;false\r\n", CsvRows(west));
    }

    [Fact]
    public void JsonAndXlsxKeepNotesWhichLookLikeFormulas()
    {
        var data = Single(At(Today, 8, 0, "=1+1"));

        var document = JsonSerializer.Deserialize(JsonExporter.Export(data), CoreJsonContext.Default.JsonExportDocument)!;
        Assert.Equal("=1+1", Assert.Single(document.Entries).Note);
        using var stream = new MemoryStream(XlsxExporter.Export(data, new ExportTexts()));
        using var workbook = SpreadsheetDocument.Open(stream, false);
        var note = Cells(workbook.WorkbookPart!, "rId2")["E2"];
        Assert.Equal("=1+1", note.InnerText);
        Assert.Null(note.CellFormula);
    }

    [Fact]
    public void InactiveTimestampsAreMarked()
    {
        var inactive = At(Today, 8) with { IsInactive = true };
        var period = new WorkCalculator(Clock()).SummarizePeriod(Today, Today, [inactive], new WorkSettings(), Today);
        var data = new ExportData(period, [inactive]);

        Assert.EndsWith(";true\r\n", Encoding.UTF8.GetString(CsvExporter.Export(data)));
        using var stream = new MemoryStream(XlsxExporter.Export(data, new ExportTexts()));
        using var workbook = SpreadsheetDocument.Open(stream, false);
        Assert.Equal("Timestamp (inactive)", Cells(workbook.WorkbookPart!, "rId2")["B2"].InnerText);
        var document = JsonSerializer.Deserialize(JsonExporter.Export(data), CoreJsonContext.Default.JsonExportDocument)!;
        Assert.True(Assert.Single(document.Entries).IsInactive);
    }

    [Fact]
    public void JsonCanBeReadBack()
    {
        var bytes = JsonExporter.Export(Data(), DefaultNow);

        using var json = JsonDocument.Parse(bytes);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal("2026-12-22", root.GetProperty("from").GetString());
        Assert.Equal("Timestamp", root.GetProperty("entries")[0].GetProperty("kind").GetString());
        Assert.Contains("\n", Encoding.UTF8.GetString(bytes));

        var document = JsonSerializer.Deserialize(bytes, CoreJsonContext.Default.JsonExportDocument)!;
        Assert.Equal(4, document.Entries.Count);
        Assert.All(document.Entries, e => Assert.False(e.IsDeleted));

        using var withoutTime = JsonDocument.Parse(JsonExporter.Export(Data()));
        Assert.False(withoutTime.RootElement.TryGetProperty("exportedAt", out _));
    }

    [Fact]
    public void SettingsKeepTheirDefaultsAndRoundTrip()
    {
        var empty = JsonSerializer.Deserialize("{}", CoreJsonContext.Default.AppSettings)!;
        Assert.Equal(480, empty.Work?.WorkdayMinutes);
        Assert.Equal(5, empty.Work!.Workdays.Count);
        Assert.NotNull(empty.Sync);

        var settings = new AppSettings { Work = new() { WorkdayMinutes = 504, Workdays = [DayOfWeek.Monday] }, Language = "de" };
        var json = JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings);
        var read = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppSettings)!;
        Assert.Contains("\"Monday\"", json);
        Assert.Equal(504, read.Work.WorkdayMinutes);
        Assert.Equal([DayOfWeek.Monday], read.Work.Workdays);
    }

    private static ExportData Single(TimeEntry entry) =>
        new(new WorkCalculator(Clock()).SummarizePeriod(Today, Today, [entry], new WorkSettings(), Today), [entry]);

    /// <summary>The CSV of a single entry without byte order mark and header.</summary>
    private static string CsvRows(TimeEntry entry)
    {
        var text = Encoding.UTF8.GetString(CsvExporter.Export(Single(entry)));
        return text[(text.IndexOf("\r\n", StringComparison.Ordinal) + 2)..];
    }

    private static Dictionary<string, Cell> Cells(WorkbookPart workbook, string id) =>
        ((WorksheetPart)workbook.GetPartById(id)).Worksheet!.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!);

    private static double Number(Cell cell) =>
        double.Parse(cell.CellValue!.Text, System.Globalization.CultureInfo.InvariantCulture);
}
