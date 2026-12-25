using System.Globalization;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Model;

namespace Timekeeper.Core.Export;

/// <summary>Writes the days of a period as an A4 report.</summary>
public static class PdfExporter
{
    /// <param name="culture">Culture of dates and times in the report.</param>
    /// <param name="createdAt">Local time shown in the footer.</param>
    public static byte[] Export(ExportData data, PdfTexts texts, CultureInfo culture, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(culture);

        return new PdfReport(data.Period, texts, culture, createdAt).Build();
    }

    private sealed class PdfReport
    {
        private const double PageWidth = 595.28;
        private const double PageHeight = 841.89;
        private const double Margin = 40;
        private const double ContentWidth = PageWidth - (2 * Margin);

        private const double Size = 9;
        private const double Leading = 11;
        private const double CellPadding = 4;
        private const double RowPadding = 3.5;
        private const double TitleSize = 16;
        private const double FooterSize = 8;
        private const double FooterBaseline = 28;
        private const double BodyBottom = 46;

        private const double Black = 0;
        private const double Quiet = 0.55;

        private const int DateColumn = 0;
        private const int TimesColumn = 1;
        private const int NoteColumn = 2;
        private const int FirstNumberColumn = 3;
        private const int Columns = 6;

        private readonly PeriodSummary _period;
        private readonly PdfTexts _texts;
        private readonly CultureInfo _culture;
        private readonly DateTimeOffset _createdAt;

        private readonly List<PdfPage> _pages = [];
        private readonly double[] _widths = new double[Columns];
        private readonly string[] _weekdays;
        private readonly double _weekdayWidth;
        private readonly List<string>[] _header = new List<string>[Columns];
        private PdfPage _page = new();
        private double _y;
        private bool _pageHasRows;

        public PdfReport(PeriodSummary period, PdfTexts texts, CultureInfo culture, DateTimeOffset createdAt)
        {
            _period = period;
            _texts = texts;
            _culture = culture;
            _createdAt = createdAt;
            _weekdays = [.. Enum.GetValues<DayOfWeek>().Select(d => PdfFont.Clean(culture.DateTimeFormat.GetAbbreviatedDayName(d)))];
            _weekdayWidth = _weekdays.Max(d => PdfFont.Regular.Width(d, Size)) + CellPadding;
        }

        public byte[] Build()
        {
            var rows = _period.Days.Select(DayRow).ToList();
            var total = TotalRow();
            MeasureColumns([.. rows, total]);

            var laidOut = rows.Select(Layout).ToList();
            var totalRow = Layout(total);
            var inactive = _period.Days.Sum(d => d.Inactive.Count);
            var inactiveLines = inactive > 0
                ? Wrap(Words(string.Format(_culture, _texts.InactiveOmitted, inactive)), PdfFont.Regular, FooterSize, ContentWidth)
                : [];
            var afterTable = totalRow.Height + (inactiveLines.Count > 0 ? (inactiveLines.Count * Leading) + 4 : 0);

            NewPage();
            DrawTitle();
            DrawHeader();
            var bodyHeight = PageHeight - Margin - HeaderHeight - BodyBottom;

            for (var i = 0; i < laidOut.Count; i++)
            {
                // The last day moves to the next page together with the total, if both fit there.
                var needed = laidOut[i].Height + (i == laidOut.Count - 1 ? afterTable : 0);
                DrawRow(laidOut[i], needed <= bodyHeight ? needed : laidOut[i].Height, bodyHeight);
            }

            DrawRow(totalRow, Math.Min(afterTable, bodyHeight), bodyHeight);

            _y -= 4;
            foreach (var line in inactiveLines)
            {
                if (_y - Leading < BodyBottom)
                {
                    NewPage();
                }

                _y -= Leading;
                _page.Text(PdfFont.Regular, FooterSize, Margin, _y + 3, line, Quiet);
            }

            DrawFooters();

            var title = string.Join(' ', Words(_texts.Title));
            return PdfDocumentWriter.Write(_pages, PageWidth, PageHeight, title, _culture.Name, _createdAt);
        }

        private sealed record Row(List<string>[] Cells, PdfFont Font, double Gray, bool StartsWeek, string Weekday, bool IsTotal);

        private sealed record LaidOutRow(Row Source, List<string>[] Lines)
        {
            public int LineCount => Math.Max(1, Lines.Max(l => l.Count));

            public double Height => (LineCount * Leading) + (2 * RowPadding);
        }

        private double HeaderHeight => (_header.Max(h => h.Count) * Leading) + (2 * RowPadding);

        /// <summary>The cells of a row as lists of words; a word is not broken unless it is wider than its column.</summary>
        private Row DayRow(DaySummary day)
        {
            var times = new List<string>();
            foreach (var slice in day.Slices)
            {
                var start = Time(slice.Start);
                if (slice.End is { } end)
                {
                    times.Add($"{start}\u2013{Time(end)},");
                }
                else
                {
                    times.Add($"{start}\u2013");
                    times.AddRange(Words(day.State == DayState.Running ? _texts.StateRunning : _texts.StateIncomplete));
                    times[^1] += ",";
                }
            }

            times.AddRange(day.Entries
                .Where(e => e.Kind == EntryKind.Duration && e.DurationMinutes is not null)
                .Select(e => DurationFormat.Format(e.DurationMinutes!.Value, showPlus: true) + ","));
            if (times.Count > 0)
            {
                times[^1] = times[^1][..^1];
            }

            var notes = day.Entries
                .Select(e => string.Join(' ', Words(e.Note)))
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.Ordinal);

            var hasEntries = day.Entries.Count > 0;
            var quiet = !hasEntries && (!day.IsDue || day.TargetMinutes == 0);
            var due = day.IsDue && !quiet;

            return new Row(
                [
                    [PdfFont.Clean(day.Date.ToString(_culture.DateTimeFormat.ShortDatePattern, _culture))],
                    times,
                    Words(string.Join("; ", notes)),
                    quiet ? [] : [DurationFormat.Format(day.WorkedMinutes)],
                    due ? [DurationFormat.Format(day.TargetMinutes)] : [],
                    due && day.DifferenceMinutes is { } difference ? [DurationFormat.Format(difference, showPlus: true)] : [],
                ],
                PdfFont.Regular,
                quiet ? Quiet : Black,
                day.Date.DayOfWeek == DayOfWeek.Monday,
                _weekdays[(int)day.Date.DayOfWeek],
                IsTotal: false);
        }

        private Row TotalRow() => new(
            [
                Words(_texts.Total),
                [],
                [],
                [DurationFormat.Format(_period.WorkedMinutes)],
                [DurationFormat.Format(_period.DueTargetMinutes)],
                [DurationFormat.Format(_period.DifferenceMinutes, showPlus: true)],
            ],
            PdfFont.Bold,
            Black,
            StartsWeek: false,
            Weekday: "",
            IsTotal: true);

        private string Time(TimeEntry entry) =>
            PdfFont.Clean(entry.Timestamp!.Value.DateTime.ToString(_culture.DateTimeFormat.ShortTimePattern, _culture));

        private void MeasureColumns(IReadOnlyList<Row> rows)
        {
            string[] titles = [_texts.Date, _texts.Times, _texts.Note, _texts.Worked, _texts.Target, _texts.Difference];

            var dateWidth = _period.Days
                .Select(d => d.Date.ToString(_culture.DateTimeFormat.ShortDatePattern, _culture))
                .Select(d => PdfFont.Regular.Width(PdfFont.Clean(d), Size))
                .DefaultIfEmpty()
                .Max();
            _widths[DateColumn] = Math.Min(_weekdayWidth + dateWidth + (2 * CellPadding), 140);

            for (var i = FirstNumberColumn; i < Columns; i++)
            {
                var header = PdfFont.Bold.Width(PdfFont.Clean(titles[i]), Size);
                var value = rows.SelectMany(r => r.Cells[i]).Max(v => PdfFont.Bold.Width(v, Size));
                _widths[i] = Math.Clamp(Math.Max(header, value) + (2 * CellPadding), 38, 70);
            }

            // Always wide enough for the two slices of a normal day. Longer content, like a correction after them,
            // only widens the column as long as this leaves half of the room to the notes.
            var sample = PdfFont.Clean(new DateTime(2000, 1, 1, 22, 58, 0).ToString(_culture.DateTimeFormat.ShortTimePattern, _culture));
            var twoSlices = PdfFont.Regular.Width($"{sample}\u2013{sample}, {sample}\u2013{sample}", Size) + (2 * CellPadding);
            var longest = rows.Max(r => PdfFont.Regular.Width(string.Join(' ', r.Cells[TimesColumn]), Size)) + (2 * CellPadding);
            var rest = ContentWidth - _widths.Sum();
            var limit = Math.Min(Math.Max(twoSlices, rest * 0.5), rest * 0.68);
            _widths[TimesColumn] = Math.Min(Math.Max(twoSlices, longest), limit);
            _widths[NoteColumn] = rest - _widths[TimesColumn];

            for (var i = 0; i < Columns; i++)
            {
                _header[i] = Wrap(Words(titles[i]), PdfFont.Bold, Size, _widths[i] - (2 * CellPadding));
            }
        }

        private LaidOutRow Layout(Row row)
        {
            var lines = new List<string>[Columns];
            for (var i = 0; i < Columns; i++)
            {
                // The label of the total may use the empty columns next to it.
                var width = row.IsTotal && i == DateColumn
                    ? _widths[DateColumn] + _widths[TimesColumn] + _widths[NoteColumn]
                    : _widths[i];

                // The date shares its column with the weekday.
                if (i == DateColumn && !row.IsTotal)
                {
                    width -= _weekdayWidth;
                }

                lines[i] = Wrap(row.Cells[i], row.Font, Size, width - (2 * CellPadding));
            }

            return new LaidOutRow(row, lines);
        }

        private static List<string> Words(string? text) =>
            [.. PdfFont.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries)];

        private static List<string> Wrap(List<string> words, PdfFont font, double size, double width)
        {
            var lines = new List<string>();
            var line = "";

            // A word may contain spaces (a time like "2:30 PM"); it is only split there if it does not fit.
            var queue = words.SelectMany(w => font.Width(w, size) <= width ? [w] : w.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            foreach (var word in queue)
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (font.Width(candidate, size) <= width)
                {
                    line = candidate;
                    continue;
                }

                if (line.Length > 0)
                {
                    lines.Add(line);
                }

                line = word;
                while (line.Length > 1 && font.Width(line, size) > width)
                {
                    var length = 1;
                    while (length < line.Length && font.Width(line[..(length + 1)], size) <= width)
                    {
                        length++;
                    }

                    lines.Add(line[..length]);
                    line = line[length..];
                }
            }

            if (line.Length > 0)
            {
                lines.Add(line);
            }

            return lines;
        }

        private void NewPage()
        {
            var continuation = _pages.Count > 0;
            _page = new PdfPage();
            _pages.Add(_page);
            _y = PageHeight - Margin;
            _pageHasRows = false;
            if (continuation)
            {
                DrawHeader();
            }
        }

        private void DrawTitle()
        {
            foreach (var line in Wrap(Words(_texts.Title), PdfFont.Bold, TitleSize, ContentWidth).Take(3))
            {
                _page.Text(PdfFont.Bold, TitleSize, Margin, _y - TitleSize + 2, line);
                _y -= TitleSize + 4;
            }

            _y -= 8;
        }

        private void DrawHeader()
        {
            var height = HeaderHeight;
            _page.Fill(Margin, _y - height, ContentWidth, height, 0.92);

            var x = Margin;
            for (var i = 0; i < Columns; i++)
            {
                for (var line = 0; line < _header[i].Count; line++)
                {
                    Cell(PdfFont.Bold, x, _widths[i], Baseline(line), _header[i][line], i >= FirstNumberColumn, Black);
                }

                x += _widths[i];
            }

            _y -= height;
            _page.Line(Margin, Margin + ContentWidth, _y, 0.8, 0.3);
        }

        /// <param name="needed">Height which has to be free, so that the row does not start a new page.</param>
        /// <param name="bodyHeight">Space for rows on a page after the first one.</param>
        private void DrawRow(LaidOutRow row, double needed, double bodyHeight)
        {
            var first = 0;
            if (_y - needed < BodyBottom && needed <= bodyHeight)
            {
                NewPage();
            }

            while (first < row.LineCount)
            {
                var fitting = (int)((_y - BodyBottom - (2 * RowPadding)) / Leading);
                var remaining = row.LineCount - first;

                // Rows are only split if they are higher than a page. A page without rows takes at least one line,
                // so that the loop always ends.
                if (fitting < remaining && (row.Height <= bodyHeight || fitting < 3) && _pageHasRows)
                {
                    NewPage();
                    continue;
                }

                var count = Math.Clamp(fitting, 1, remaining);
                DrawLines(row, first, count);
                first += count;
            }
        }

        private void DrawLines(LaidOutRow row, int first, int count)
        {
            var source = row.Source;
            if (source.IsTotal)
            {
                _page.Line(Margin, Margin + ContentWidth, _y, 1.2, 0);
            }
            else if (source.StartsWeek && _pageHasRows && first == 0)
            {
                _page.Line(Margin, Margin + ContentWidth, _y, 1, 0.45);
            }

            var x = Margin;
            for (var i = 0; i < Columns; i++)
            {
                var lines = row.Lines[i];
                var left = x;
                var width = _widths[i];
                if (i == DateColumn && !source.IsTotal)
                {
                    if (first == 0)
                    {
                        _page.Text(source.Font, Size, x + CellPadding, Baseline(0), source.Weekday, source.Gray);
                    }

                    left += _weekdayWidth;
                    width -= _weekdayWidth;
                }

                for (var line = first; line < Math.Min(first + count, lines.Count); line++)
                {
                    Cell(source.Font, left, width, Baseline(line - first), lines[line], i >= FirstNumberColumn, source.Gray);
                }

                x += _widths[i];
            }

            _y -= (count * Leading) + (2 * RowPadding);
            _pageHasRows = true;
            if (!source.IsTotal)
            {
                _page.Line(Margin, Margin + ContentWidth, _y, 0.4, 0.82);
            }
        }

        private double Baseline(int line) => _y - RowPadding - (line * Leading) - Size + 0.8;

        private void Cell(PdfFont font, double x, double width, double baseline, string text, bool alignRight, double gray)
        {
            var left = alignRight ? x + width - CellPadding - font.Width(text, Size) : x + CellPadding;
            _page.Text(font, Size, left, baseline, text, gray);
        }

        private void DrawFooters()
        {
            var created = string.Join(' ', Words(string.Format(
                _culture, _texts.Created, _createdAt.DateTime.ToString("g", _culture))));
            for (var i = 0; i < _pages.Count; i++)
            {
                var number = string.Join(' ', Words(string.Format(_culture, _texts.Page, i + 1, _pages.Count)));
                _pages[i].Text(PdfFont.Regular, FooterSize, Margin, FooterBaseline, created, Quiet);
                _pages[i].Text(
                    PdfFont.Regular,
                    FooterSize,
                    PageWidth - Margin - PdfFont.Regular.Width(number, FooterSize),
                    FooterBaseline,
                    number,
                    Quiet);
            }
        }
    }
}
