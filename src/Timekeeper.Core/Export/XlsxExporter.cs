using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;

namespace Timekeeper.Core.Export;

/// <summary>
/// Writes a minimal Office Open XML workbook. Durations are decimal hours, because Excel cannot show
/// negative values in a time format.
/// </summary>
public static class XlsxExporter
{
    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelationshipsNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationshipsNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string ContentTypePrefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private const int MaxSheetNameLength = 31;
    private const int MaxCellTextLength = 32767;

    // Indexes into cellXfs of the style sheet.
    private const int DefaultStyle = 0;
    private const int BoldStyle = 1;
    private const int DateStyle = 2;
    private const int WeekdayStyle = 3;
    private const int HoursStyle = 4;
    private const int TimeStyle = 5;
    private const int BoldHoursStyle = 6;

    private static readonly int ExcelEpoch = new DateOnly(1899, 12, 30).DayNumber;

    public static byte[] Export(ExportData data, ExportTexts texts)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(texts);

        var daysName = SheetName(texts.DaysSheet, "Days");
        var entriesName = SheetName(texts.EntriesSheet, "Entries");
        if (string.Equals(daysName, entriesName, StringComparison.OrdinalIgnoreCase))
        {
            entriesName = entriesName[..Math.Min(entriesName.Length, MaxSheetNameLength - 2)] + " 2";
        }

        var days = DaysSheet(data.Period, texts);
        var entries = EntriesSheet(data, texts);

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WritePart(zip, "[Content_Types].xml", WriteContentTypes);
            WritePart(zip, "_rels/.rels", w => WriteRelationships(w, ("officeDocument", "xl/workbook.xml")));
            WritePart(zip, "xl/workbook.xml", w => WriteWorkbook(w, (daysName, days), (entriesName, entries)));
            WritePart(zip, "xl/_rels/workbook.xml.rels", w => WriteRelationships(
                w,
                ("worksheet", "worksheets/sheet1.xml"),
                ("worksheet", "worksheets/sheet2.xml"),
                ("styles", "styles.xml")));
            WritePart(zip, "xl/styles.xml", WriteStyles);
            WritePart(zip, "xl/worksheets/sheet1.xml", w => WriteSheet(w, days));
            WritePart(zip, "xl/worksheets/sheet2.xml", w => WriteSheet(w, entries));
        }

        return stream.ToArray();
    }

    private sealed record Cell(int Style = DefaultStyle, double? Number = null, string? Text = null, string? Formula = null);

    /// <param name="Rows">Header and data rows; they are covered by the autofilter.</param>
    /// <param name="Footer">Rows after an empty row, outside the autofilter.</param>
    private sealed record Sheet(double[] Widths, List<Cell?[]> Rows, List<Cell?[]> Footer)
    {
        public string LastColumn => Column(Widths.Length - 1);
    }

    private static Sheet DaysSheet(PeriodSummary period, ExportTexts texts)
    {
        List<Cell?[]> rows =
        [
            Header(texts.Date, texts.Weekday, texts.Worked, texts.Target, texts.Difference,
                texts.DifferenceText, texts.Start, texts.End, texts.State),
        ];

        foreach (var day in period.Days)
        {
            var date = Serial(day.Date);
            var start = day.Slices.Count > 0 ? day.Slices[0].Start : null;
            var end = day.Slices.Count > 0 ? day.Slices[^1].End : null;
            rows.Add(
            [
                new(DateStyle, date),
                new(WeekdayStyle, date),
                Hours(day.WorkedMinutes),
                day.IsDue ? Hours(day.TargetMinutes) : null,
                day.DifferenceMinutes is { } difference ? Hours(difference) : null,
                day.DifferenceMinutes is { } signed ? new(Text: DurationFormat.Format(signed, showPlus: true)) : null,
                TimeOfDay(start),
                TimeOfDay(end),
                day.Entries.Count > 0 ? new(Text: StateText(day.State, texts)) : null,
            ]);
        }

        List<Cell?[]> footer = [];
        if (period.Days.Count > 0)
        {
            var last = rows.Count;
            Cell Sum(string column, int minutes) =>
                new(BoldHoursStyle, minutes / 60.0, Formula: string.Create(CultureInfo.InvariantCulture, $"SUM({column}2:{column}{last})"));

            footer.Add(
            [
                new(BoldStyle, Text: texts.Total),
                null,
                Sum("C", period.WorkedMinutes),
                Sum("D", period.DueTargetMinutes),
                Sum("E", period.DifferenceMinutes),
                new(BoldStyle, Text: DurationFormat.Format(period.DifferenceMinutes, showPlus: true)),
            ]);
        }

        return new Sheet([12, 13, 13, 13, 16, 19, 8, 8, 14], rows, footer);
    }

    private static Sheet EntriesSheet(ExportData data, ExportTexts texts)
    {
        List<Cell?[]> rows = [Header(texts.Date, texts.Kind, texts.Time, texts.Duration, texts.Note, texts.Id)];

        foreach (var entry in data.ExportedEntries())
        {
            rows.Add(
            [
                new(DateStyle, Serial(entry.Date)),
                new(Text: entry.Kind == EntryKind.Duration ? texts.KindDuration : entry.IsInactive ? texts.KindInactive : texts.KindTimestamp),
                TimeOfDay(entry),
                entry.DurationMinutes is { } minutes ? Hours(minutes) : null,
                entry.Note is { } note ? new(Text: note) : null,
                new(Text: entry.Id.ToString()),
            ]);
        }

        return new Sheet([12, 20, 8, 14, 50, 38], rows, []);
    }

    private static Cell?[] Header(params string[] titles) => [.. titles.Select(t => new Cell(BoldStyle, Text: t))];

    private static Cell Hours(int minutes) => new(HoursStyle, minutes / 60.0);

    private static Cell? TimeOfDay(TimeEntry? entry) =>
        entry?.Timestamp is { } timestamp ? new(TimeStyle, timestamp.TimeOfDay.TotalDays) : null;

    private static double Serial(DateOnly date) => date.DayNumber - ExcelEpoch;

    private static string StateText(DayState state, ExportTexts texts) => state switch
    {
        DayState.Running => texts.StateRunning,
        DayState.Incomplete => texts.StateIncomplete,
        _ => texts.StateComplete,
    };

    private static string SheetName(string? name, string fallback)
    {
        var cleaned = new string([.. Sanitize(name ?? "").Where(c => c is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\') && !char.IsControl(c))]);
        if (cleaned.Length > MaxSheetNameLength)
        {
            var length = char.IsHighSurrogate(cleaned[MaxSheetNameLength - 1]) ? MaxSheetNameLength - 1 : MaxSheetNameLength;
            cleaned = cleaned[..length];
        }

        // "History" is reserved by Excel.
        cleaned = cleaned.Trim().Trim('\'').Trim();
        return cleaned.Length == 0 || cleaned.Equals("History", StringComparison.OrdinalIgnoreCase) ? fallback : cleaned;
    }

    /// <summary>Removes characters which are not allowed in XML 1.0.</summary>
    private static string Sanitize(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
            {
                result.Append(text[i]);
            }
            else if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]))
            {
                result.Append(text[i]).Append(text[++i]);
            }
        }

        return result.ToString();
    }

    private static string Column(int index) => ((char)('A' + index)).ToString();

    private static void WritePart(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize };
        using var writer = XmlWriter.Create(stream, settings);
        writer.WriteStartDocument(standalone: true);
        write(writer);
        writer.WriteEndDocument();
    }

    private static void Element(XmlWriter writer, string name, string ns, params (string Name, string Value)[] attributes)
    {
        writer.WriteStartElement(name, ns);
        Attributes(writer, attributes);
        writer.WriteEndElement();
    }

    private static void Attributes(XmlWriter writer, params (string Name, string Value)[] attributes)
    {
        foreach (var (name, value) in attributes)
        {
            writer.WriteAttributeString(name, value);
        }
    }

    private static string Invariant(IFormattable value) => value.ToString(null, CultureInfo.InvariantCulture);

    private static void WriteContentTypes(XmlWriter writer)
    {
        writer.WriteStartElement("Types", ContentTypesNs);
        Element(writer, "Default", ContentTypesNs,
            ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
        Element(writer, "Default", ContentTypesNs, ("Extension", "xml"), ("ContentType", "application/xml"));
        (string Path, string Type)[] parts =
        [
            ("/xl/workbook.xml", "sheet.main"),
            ("/xl/styles.xml", "styles"),
            ("/xl/worksheets/sheet1.xml", "worksheet"),
            ("/xl/worksheets/sheet2.xml", "worksheet"),
        ];
        foreach (var (path, type) in parts)
        {
            Element(writer, "Override", ContentTypesNs, ("PartName", path), ("ContentType", $"{ContentTypePrefix}{type}+xml"));
        }

        writer.WriteEndElement();
    }

    private static void WriteRelationships(XmlWriter writer, params (string Type, string Target)[] relationships)
    {
        writer.WriteStartElement("Relationships", PackageRelationshipsNs);
        for (var i = 0; i < relationships.Length; i++)
        {
            Element(writer, "Relationship", PackageRelationshipsNs,
                ("Id", $"rId{Invariant(i + 1)}"),
                ("Type", $"{RelationshipsNs}/{relationships[i].Type}"),
                ("Target", relationships[i].Target));
        }

        writer.WriteEndElement();
    }

    private static void WriteWorkbook(XmlWriter writer, params (string Name, Sheet Sheet)[] sheets)
    {
        writer.WriteStartElement("workbook", MainNs);
        writer.WriteAttributeString("xmlns", "r", null, RelationshipsNs);

        writer.WriteStartElement("sheets", MainNs);
        for (var i = 0; i < sheets.Length; i++)
        {
            writer.WriteStartElement("sheet", MainNs);
            Attributes(writer, ("name", sheets[i].Name), ("sheetId", Invariant(i + 1)));
            writer.WriteAttributeString("id", RelationshipsNs, $"rId{Invariant(i + 1)}");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();

        writer.WriteStartElement("definedNames", MainNs);
        for (var i = 0; i < sheets.Length; i++)
        {
            var (name, sheet) = sheets[i];
            writer.WriteStartElement("definedName", MainNs);
            Attributes(writer, ("name", "_xlnm._FilterDatabase"), ("localSheetId", Invariant(i)), ("hidden", "1"));
            writer.WriteString($"'{name.Replace("'", "''")}'!$A$1:${sheet.LastColumn}${Invariant(sheet.Rows.Count)}");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteSheet(XmlWriter writer, Sheet sheet)
    {
        writer.WriteStartElement("worksheet", MainNs);

        writer.WriteStartElement("sheetViews", MainNs);
        writer.WriteStartElement("sheetView", MainNs);
        writer.WriteAttributeString("workbookViewId", "0");
        Element(writer, "pane", MainNs, ("ySplit", "1"), ("topLeftCell", "A2"), ("activePane", "bottomLeft"), ("state", "frozen"));
        writer.WriteEndElement();
        writer.WriteEndElement();

        writer.WriteStartElement("cols", MainNs);
        for (var i = 0; i < sheet.Widths.Length; i++)
        {
            var column = Invariant(i + 1);
            Element(writer, "col", MainNs,
                ("min", column), ("max", column), ("width", Invariant(sheet.Widths[i])), ("customWidth", "1"));
        }

        writer.WriteEndElement();

        writer.WriteStartElement("sheetData", MainNs);
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            WriteRow(writer, i + 1, sheet.Rows[i]);
        }

        for (var i = 0; i < sheet.Footer.Count; i++)
        {
            WriteRow(writer, sheet.Rows.Count + 2 + i, sheet.Footer[i]);
        }

        writer.WriteEndElement();

        Element(writer, "autoFilter", MainNs, ("ref", $"A1:{sheet.LastColumn}{Invariant(sheet.Rows.Count)}"));
        writer.WriteEndElement();
    }

    private static void WriteRow(XmlWriter writer, int number, Cell?[] cells)
    {
        writer.WriteStartElement("row", MainNs);
        writer.WriteAttributeString("r", Invariant(number));
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] is not { } cell)
            {
                continue;
            }

            writer.WriteStartElement("c", MainNs);
            Attributes(writer, ("r", Column(i) + Invariant(number)), ("s", Invariant(cell.Style)));
            if (cell.Text is { } text)
            {
                text = Sanitize(text.Length > MaxCellTextLength ? text[..MaxCellTextLength] : text);
                writer.WriteAttributeString("t", "inlineStr");
                writer.WriteStartElement("is", MainNs);
                writer.WriteStartElement("t", MainNs);
                writer.WriteAttributeString("xml", "space", null, "preserve");
                writer.WriteString(text);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            else
            {
                if (cell.Formula is not null)
                {
                    writer.WriteElementString("f", MainNs, cell.Formula);
                }

                writer.WriteElementString("v", MainNs, Invariant(cell.Number.GetValueOrDefault()));
            }

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter writer)
    {
        writer.WriteStartElement("styleSheet", MainNs);

        (int Id, string Code)[] formats = [(164, "yyyy-mm-dd"), (165, "dddd"), (166, "hh:mm")];
        List("numFmts", formats.Length, () =>
        {
            foreach (var (id, code) in formats)
            {
                Element(writer, "numFmt", MainNs, ("numFmtId", Invariant(id)), ("formatCode", code));
            }
        });

        List("fonts", 2, () =>
        {
            Font(bold: false);
            Font(bold: true);
        });

        // Excel expects these two fills.
        List("fills", 2, () =>
        {
            foreach (var pattern in (string[])["none", "gray125"])
            {
                writer.WriteStartElement("fill", MainNs);
                Element(writer, "patternFill", MainNs, ("patternType", pattern));
                writer.WriteEndElement();
            }
        });

        List("borders", 1, () => Element(writer, "border", MainNs));
        List("cellStyleXfs", 1, () => Element(writer, "xf", MainNs, ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")));

        // Order matches the style constants. Number format 2 is the built-in "0.00".
        (int Format, int Font)[] styles = [(0, 0), (0, 1), (164, 0), (165, 0), (2, 0), (166, 0), (2, 1)];
        List("cellXfs", styles.Length, () =>
        {
            foreach (var (format, font) in styles)
            {
                Element(writer, "xf", MainNs,
                    ("numFmtId", Invariant(format)), ("fontId", Invariant(font)), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"),
                    ("applyNumberFormat", "1"), ("applyFont", "1"));
            }
        });

        List("cellStyles", 1, () => Element(writer, "cellStyle", MainNs, ("name", "Normal"), ("xfId", "0"), ("builtinId", "0")));

        writer.WriteEndElement();

        void List(string name, int count, Action content)
        {
            writer.WriteStartElement(name, MainNs);
            writer.WriteAttributeString("count", Invariant(count));
            content();
            writer.WriteEndElement();
        }

        void Font(bool bold)
        {
            writer.WriteStartElement("font", MainNs);
            if (bold)
            {
                Element(writer, "b", MainNs);
            }

            Element(writer, "sz", MainNs, ("val", "11"));
            Element(writer, "name", MainNs, ("val", "Calibri"));
            writer.WriteEndElement();
        }
    }
}
