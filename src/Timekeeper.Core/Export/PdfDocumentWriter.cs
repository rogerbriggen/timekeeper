using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Timekeeper.Core.Export;

/// <summary>The drawing operations of one page. Coordinates are in points from the bottom left corner.</summary>
internal sealed class PdfPage
{
    private readonly MemoryStream _content = new();

    public void Text(PdfFont font, double size, double x, double y, string text, double gray = 0)
    {
        Write($"BT {gray:0.###} g /{font.Resource} {size:0.###} Tf {x:0.###} {y:0.###} Td (");
        foreach (var c in text)
        {
            var code = PdfFont.Code(c);
            if (code is (byte)'(' or (byte)')' or (byte)'\\')
            {
                _content.WriteByte((byte)'\\');
            }

            _content.WriteByte(code);
        }

        Write($") Tj ET\n");
    }

    public void Line(double x1, double x2, double y, double width, double gray) =>
        Write($"{gray:0.###} G {width:0.###} w {x1:0.###} {y:0.###} m {x2:0.###} {y:0.###} l S\n");

    public void Fill(double x, double y, double width, double height, double gray) =>
        Write($"{gray:0.###} g {x:0.###} {y:0.###} {width:0.###} {height:0.###} re f\n");

    public byte[] Compressed()
    {
        using var result = new MemoryStream();
        using (var zlib = new ZLibStream(result, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(_content.GetBuffer(), 0, (int)_content.Length);
        }

        return result.ToArray();
    }

    private void Write(FormattableString operation) =>
        _content.Write(Encoding.ASCII.GetBytes(operation.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>Assembles the objects and the cross reference table of a PDF file.</summary>
internal static class PdfDocumentWriter
{
    // Object numbers of the fixed objects; each page adds a page and a content object.
    private const int Catalog = 1;
    private const int Pages = 2;
    private const int RegularFont = 3;
    private const int BoldFont = 4;
    private const int Info = 5;
    private const int FirstPage = 6;

    public static byte[] Write(
        IReadOnlyList<PdfPage> pages, double width, double height, string title, string language, DateTimeOffset createdAt)
    {
        using var file = new MemoryStream();
        var offsets = new List<long>();

        void Ascii(FormattableString text) => file.Write(Encoding.ASCII.GetBytes(text.ToString(CultureInfo.InvariantCulture)));

        void Object(FormattableString body)
        {
            offsets.Add(file.Position);
            Ascii($"{offsets.Count} 0 obj\n");
            Ascii(body);
            Ascii($"\nendobj\n");
        }

        // The comment with bytes above 127 marks the file as binary.
        Ascii($"%PDF-1.7\n");
        file.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);

        var lang = language.Length > 0 && language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? $" /Lang ({language})"
            : "";
        var kids = string.Join(' ', Enumerable.Range(0, pages.Count)
            .Select(i => string.Create(CultureInfo.InvariantCulture, $"{FirstPage + (2 * i)} 0 R")));

        Object($"<< /Type /Catalog /Pages {Pages} 0 R{lang} /ViewerPreferences << /DisplayDocTitle true >> >>");
        Object($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");
        foreach (var font in (PdfFont[])[PdfFont.Regular, PdfFont.Bold])
        {
            Object($"<< /Type /Font /Subtype /Type1 /BaseFont /{font.BaseFont} /Encoding /WinAnsiEncoding >>");
        }

        var titleHex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title));
        var offset = createdAt.Offset;
        var zone = string.Create(
            CultureInfo.InvariantCulture,
            $"{(offset < TimeSpan.Zero ? '-' : '+')}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'");
        Object($"<< /Title <FEFF{titleHex}> /Producer (Timekeeper) /CreationDate (D:{createdAt:yyyyMMddHHmmss}{zone}) >>");

        for (var i = 0; i < pages.Count; i++)
        {
            Object($"<< /Type /Page /Parent {Pages} 0 R /MediaBox [0 0 {width:0.##} {height:0.##}] /Resources << /Font << /{PdfFont.Regular.Resource} {RegularFont} 0 R /{PdfFont.Bold.Resource} {BoldFont} 0 R >> >> /Contents {FirstPage + (2 * i) + 1} 0 R >>");

            var content = pages[i].Compressed();
            offsets.Add(file.Position);
            Ascii($"{offsets.Count} 0 obj\n<< /Length {content.Length} /Filter /FlateDecode >>\nstream\n");
            file.Write(content);
            Ascii($"\nendstream\nendobj\n");
        }

        var xref = file.Position;
        Ascii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var position in offsets)
        {
            Ascii($"{position:0000000000} 00000 n \n");
        }

        Ascii($"trailer\n<< /Size {offsets.Count + 1} /Root {Catalog} 0 R /Info {Info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return file.ToArray();
    }
}
