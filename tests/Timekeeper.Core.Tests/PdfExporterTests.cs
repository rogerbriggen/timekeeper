using System.Globalization;
using System.Text;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Export;
using Timekeeper.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using static Timekeeper.Core.Tests.TestData;

namespace Timekeeper.Core.Tests;

public class PdfExporterTests
{
    private static readonly CultureInfo Swiss = CultureInfo.GetCultureInfo("de-CH");
    private static readonly CultureInfo American = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateOnly First = new(2026, 12, 1);
    private static readonly DateOnly Last = new(2026, 12, 31);

    private static byte[] Export(
        IReadOnlyList<TimeEntry> entries,
        DateOnly from,
        DateOnly to,
        CultureInfo? culture = null,
        PdfTexts? texts = null,
        DateOnly? firstDate = null)
    {
        var period = new WorkCalculator(Clock()).SummarizePeriod(from, to, entries, new WorkSettings(), firstDate ?? First);
        return PdfExporter.Export(new ExportData(period, entries), texts ?? new PdfTexts(), culture ?? Swiss, DefaultNow);
    }

    private static List<TimeEntry> NormalDays(DateOnly from, DateOnly to)
    {
        var entries = new List<TimeEntry>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            entries.AddRange([At(date, 7, 58, "Office"), At(date, 12, 1), At(date, 12, 45), At(date, 17, 20)]);
        }

        return entries;
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join('\n', document.GetPages().Select(p => p.Text));
    }

    /// <summary>All words are on the page and none covers another one.</summary>
    private static void AssertCleanLayout(Page page)
    {
        var boxes = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).Select(w => (w.Text, Box: w.BoundingBox)).ToList();
        Assert.All(boxes, b =>
        {
            Assert.InRange(b.Box.Left, 39.5, 556);
            Assert.InRange(b.Box.Right, 39.5, 556);
            Assert.InRange(b.Box.Bottom, 20, 820);
        });

        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i].Box, boxes[j].Box);
                var overlaps = a.Left < b.Right - 0.5 && b.Left < a.Right - 0.5 && a.Bottom < b.Top - 0.5 && b.Bottom < a.Top - 0.5;
                Assert.False(overlaps, $"'{boxes[i].Text}' overlaps '{boxes[j].Text}'");
            }
        }
    }

    [Theory]
    [InlineData("de-CH")]
    [InlineData("en-US")]
    public void AFullMonthFitsOnOneA4Page(string culture)
    {
        var pdf = Export(NormalDays(First, Last), First, Last, CultureInfo.GetCultureInfo(culture));

        using var document = PdfDocument.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        var page = document.GetPage(1);
        Assert.Equal(595.28, page.Width, 2);
        Assert.Equal(841.89, page.Height, 2);
        Assert.Contains("Page 1 of 1", page.Text);
        Assert.Contains("Total", page.Text);
        AssertCleanLayout(page);
    }

    [Fact]
    public void AYearRepeatsTheHeaderAndListsEveryDayOnce()
    {
        var from = new DateOnly(2027, 1, 1);
        var to = new DateOnly(2027, 12, 31);

        using var document = PdfDocument.Open(Export([], from, to));

        Assert.True(document.NumberOfPages > 5);
        var words = new List<string>();
        foreach (var page in document.GetPages())
        {
            Assert.Contains("Difference", page.Text);
            Assert.Contains($"Page {page.Number} of {document.NumberOfPages}", page.Text);
            words.AddRange(page.GetWords().Where(w => w.BoundingBox.Bottom > 40).Select(w => w.Text));
            AssertCleanLayout(page);
        }

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var text = date.ToString("d", Swiss);
            Assert.Single(words, w => w == text);
        }
    }

    [Fact]
    public void HasMetadataAndIsDeterministic()
    {
        var entries = NormalDays(First, First);
        var texts = new PdfTexts { Title = "Arbeitszeit \u2013 Dezember (\u00e4)" };

        var pdf = Export(entries, First, Last, texts: texts);

        Assert.Equal(pdf, Export(entries, First, Last, texts: texts));
        using var document = PdfDocument.Open(pdf);
        Assert.Equal(texts.Title, document.Information.Title);
        Assert.Equal("Timekeeper", document.Information.Producer);
        Assert.Equal("D:20261224143045+01'00'", document.Information.CreationDate);
        Assert.Contains("/Lang (de-CH)", Encoding.Latin1.GetString(pdf));
        Assert.Equal(1.7, document.Version);
    }

    [Theory]
    [InlineData("\u00e4\u00f6\u00fc \u00c9 \u20ac \u2013 \u201eq\u201c", "\u00e4\u00f6\u00fc \u00c9 \u20ac \u2013 \u201eq\u201c")]
    [InlineData(@"a(b) c) (d \e\", @"a(b) c) (d \e\")]
    [InlineData("\u0142\u010d\u0151 \u65e5 \ud83d\ude00", "lco ? ?")]
    [InlineData("a\u0308 1\u22122\nnext\u202fPM\u00a0x\u00ady", "\u00e4 1-2 next PM xy")]
    public void EncodesText(string note, string expected)
    {
        var entry = At(First, 8) with { Note = note };

        Assert.Contains(expected, Text(Export([entry], First, First)));
    }

    [Fact]
    public void ReplacesBrokenCharacters()
    {
        // Not part of the theory, because the test runner cannot pass on an unpaired surrogate.
        var entry = At(First, 8) with { Note = "a\ud800b\uffffc" };

        Assert.Contains("a?b?c", Text(Export([entry], First, First)));
    }

    [Fact]
    public void ShowsTimesDurationsNotesAndTotals()
    {
        TimeEntry[] entries =
        [
            At(First, 7, 58, "Project"), At(First, 12, 1, "Project"), At(First, 12, 45, "Review"), At(First, 17, 20),
            Amount(First, -30, "Break"),
            At(First.AddDays(1), 8) with { IsInactive = true, Note = "Geofence" },
            At(First.AddDays(2), 6, 7),
        ];

        var text = Text(Export(entries, First, First.AddDays(2)));

        Assert.Contains("07:58\u201312:01, 12:45\u201317:20, -0:30", text);
        Assert.Contains("Project; Review; Break", text);
        Assert.Contains("06:07\u2013 Incomplete", text);
        Assert.Contains("Inactive timestamps not included: 1", text);
        Assert.DoesNotContain("Geofence", text);
        Assert.DoesNotContain("08:00\u2013", text);

        // Worked 8:08 of 24:00 due hours.
        Assert.Contains("8:08", text);
        Assert.Contains("24:00", text);
        Assert.Contains("-15:52", text);
    }

    [Fact]
    public void MarksARunningDayAndLeavesDaysWhichAreNotDueEmpty()
    {
        var pdf = Export([At(Today, 13)], Today, Today.AddDays(1), firstDate: Today);

        using var document = PdfDocument.Open(pdf);
        var page = document.GetPage(1);
        Assert.Contains("13:00\u2013 Running", page.Text);
        Assert.DoesNotContain("Inactive", page.Text);

        // Tomorrow is not due: there is nothing but the weekday and the date in its line.
        var date = page.GetWords().Single(w => w.Text == "25.12.2026");
        var line = page.GetWords().Where(w => Math.Abs(w.BoundingBox.Bottom - date.BoundingBox.Bottom) < 3);
        Assert.Equal(2, line.Count());
    }

    [Fact]
    public void ShowsNoZerosOnFreeDaysWithoutEntries()
    {
        // Saturday without entries, Sunday with work.
        var saturday = new DateOnly(2026, 12, 5);
        var sunday = saturday.AddDays(1);
        var pdf = Export([At(sunday, 8), At(sunday, 9)], saturday, sunday);

        using var document = PdfDocument.Open(pdf);
        var words = document.GetPage(1).GetWords().ToList();
        List<string> Line(string date)
        {
            var bottom = words.Single(w => w.Text == date).BoundingBox.Bottom;
            return [.. words.Where(w => Math.Abs(w.BoundingBox.Bottom - bottom) < 3).Select(w => w.Text)];
        }

        Assert.Equal(2, Line("05.12.2026").Count);
        Assert.Contains("1:00", Line("06.12.2026"));
        Assert.Contains("+1:00", Line("06.12.2026"));
    }

    [Fact]
    public void UsesTheCultureForDatesAndTimes()
    {
        var entries = NormalDays(First, First);

        var american = Text(Export(entries, First, First, American));
        Assert.Contains("12/1/2026", american);
        Assert.Contains("7:58 AM\u201312:01 PM,", american);
        Assert.Contains("Created on 12/24/2026 2:30 PM", american);

        var swiss = Text(Export(entries, First, First, Swiss));
        Assert.Contains("01.12.2026", swiss);
        Assert.Contains("07:58\u201312:01", swiss);
        Assert.Contains("Created on 24.12.2026 14:30", swiss);
    }

    [Fact]
    public void LongTextsStayInTheirColumns()
    {
        var note = "Workshop with the customer about the new interface " + new string('W', 150) + " end";
        List<TimeEntry> entries = [At(First, 8, 0, note)];
        entries.AddRange(Enumerable.Range(9, 9).Select(hour => At(First, hour)));
        entries.AddRange([Amount(First, -30), Amount(First, 90)]);

        using var document = PdfDocument.Open(Export(entries, First, First, American));

        var page = document.GetPage(1);
        AssertCleanLayout(page);
        var words = page.GetWords().ToList();
        var noteHeader = words.Single(w => w.Text == "Note").BoundingBox.Left;
        var workedHeader = words.Single(w => w.Text == "Worked").BoundingBox.Left;
        var noteWords = words.Where(w => w.Text.Contains("WW") || w.Text is "Workshop" or "interface" or "customer").ToList();
        Assert.All(noteWords, w => Assert.InRange(w.BoundingBox.Left, noteHeader - 0.5, workedHeader));
        Assert.All(noteWords, w => Assert.True(w.BoundingBox.Right <= workedHeader, w.Text));
        Assert.All(words.Where(w => w.Text.Contains('\u2013')), w => Assert.True(w.BoundingBox.Right <= noteHeader));
        Assert.Equal(150, words.Where(w => w.Text.Contains("WW")).Sum(w => w.Text.Count(c => c == 'W')));
    }

    [Fact]
    public void ARowHigherThanAPageIsSplitWithoutLosingText()
    {
        var note = string.Join(' ', Enumerable.Range(0, 3000).Select(i => $"n{i}."));
        var entry = At(First, 8) with { Note = note };

        using var document = PdfDocument.Open(Export([entry], First, First.AddDays(1)));

        Assert.True(document.NumberOfPages > 1);
        var words = new List<string>();
        foreach (var page in document.GetPages())
        {
            Assert.Contains("Difference", page.Text);
            AssertCleanLayout(page);
            words.AddRange(page.GetWords().Select(w => w.Text));
        }

        Assert.Equal(note.Split(' '), words.Where(w => w.StartsWith('n') && w.EndsWith('.')));
    }

    [Fact]
    public void TheTotalMovesToTheNextPageTogetherWithTheLastDay()
    {
        // Whatever number of days ends near the bottom of the page, the total is never alone below a header.
        for (var days = 30; days <= 60; days++)
        {
            using var document = PdfDocument.Open(Export([], First, First.AddDays(days - 1)));
            var last = document.GetPage(document.NumberOfPages);

            Assert.Contains("Total", last.Text);
            Assert.Contains(First.AddDays(days - 1).ToString("d", Swiss), last.Text);
        }
    }
}
