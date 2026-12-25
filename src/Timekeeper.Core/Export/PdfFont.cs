using System.Globalization;
using System.Text;

namespace Timekeeper.Core.Export;

/// <summary>
/// One of the two standard fonts with WinAnsiEncoding: encoding and glyph widths.
/// The widths are those of Arial, which has the metrics of Helvetica.
/// </summary>
internal sealed class PdfFont
{
    // Characters of the codes 0x80 to 0x9F; '\0' marks unused codes.
    private const string HighCharacters =
        "\u20AC\0\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\0\u017D\0"
        + "\0\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\0\u017E\u0178";

    public static readonly PdfFont Regular = new("F1", "Helvetica",
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584, 0,
        556, 0, 222, 556, 333, 1000, 556, 556, 333, 1000, 667, 333, 1000, 0, 611, 0,
        0, 222, 222, 333, 333, 350, 556, 1000, 333, 1000, 500, 333, 944, 0, 500, 667,
        278, 333, 556, 556, 556, 556, 260, 556, 333, 737, 370, 556, 584, 333, 737, 552,
        400, 549, 333, 333, 333, 576, 537, 333, 333, 333, 365, 556, 834, 834, 834, 611,
        667, 667, 667, 667, 667, 667, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278,
        722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 500, 556, 556, 556, 556, 278, 278, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 549, 611, 556, 556, 556, 556, 500, 556, 500,
    ]);

    public static readonly PdfFont Bold = new("F2", "Helvetica-Bold",
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
        611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584, 0,
        556, 0, 278, 556, 500, 1000, 556, 556, 333, 1000, 667, 333, 1000, 0, 611, 0,
        0, 278, 278, 500, 500, 350, 556, 1000, 333, 1000, 556, 333, 944, 0, 500, 667,
        278, 333, 556, 556, 556, 556, 280, 556, 333, 737, 370, 556, 584, 333, 737, 552,
        400, 549, 333, 333, 333, 611, 556, 333, 333, 333, 365, 556, 834, 834, 834, 611,
        722, 722, 722, 722, 722, 722, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278,
        722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 556, 556, 556, 556, 556, 278, 278, 278, 278,
        611, 611, 611, 611, 611, 611, 611, 549, 611, 611, 611, 611, 611, 556, 611, 556,
    ]);

    // Widths of the codes 32 to 255 in thousandths of the font size.
    private readonly int[] _widths;

    private PdfFont(string resource, string baseFont, int[] widths)
    {
        Resource = resource;
        BaseFont = baseFont;
        _widths = widths;
    }

    public string Resource { get; }

    public string BaseFont { get; }

    /// <summary>Width of a text which has been passed through <see cref="Clean"/>.</summary>
    public double Width(string text, double size)
    {
        var sum = 0;
        foreach (var c in text)
        {
            sum += _widths[Code(c) - 32];
        }

        return sum * size / 1000;
    }

    public static byte Code(char c)
    {
        if (c is >= ' ' and <= '~' or >= '\u00A0' and <= '\u00FF')
        {
            return (byte)c;
        }

        var high = c == '\0' ? -1 : HighCharacters.IndexOf(c);
        return high >= 0 ? (byte)(0x80 + high) : (byte)'?';
    }

    private static bool IsEncodable(char c) => c == '?' || Code(c) != '?';

    /// <summary>
    /// Reduces a text to characters of WinAnsi. Every kind of white space and control character becomes a plain space.
    /// </summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        // Unpaired surrogates and noncharacters would make the normalization throw.
        var valid = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var noncharacter = (rune.Value & 0xFFFE) == 0xFFFE || rune.Value is >= 0xFDD0 and <= 0xFDEF;
            valid.Append(noncharacter ? "?" : rune.ToString());
        }

        var result = new StringBuilder(valid.Length);
        foreach (var rune in valid.ToString().Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                result.Append(' ');
            }
            else if (rune.IsBmp && IsEncodable((char)rune.Value) && rune.Value != 0xAD)
            {
                result.Append((char)rune.Value);
            }
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.NonSpacingMark))
            {
                result.Append(Replacement(rune));
            }
        }

        return result.ToString();
    }

    private static string Replacement(Rune rune)
    {
        var simple = rune.Value switch
        {
            0x2212 or 0x2010 or 0x2011 => "-",
            0x0141 => "L",
            0x0142 => "l",
            0x0110 => "D",
            0x0111 => "d",
            0x0126 => "H",
            0x0127 => "h",
            0x0131 => "i",
            _ => null,
        };
        if (simple is not null)
        {
            return simple;
        }

        var letters = rune.ToString().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray();
        return letters.Length > 0 && letters.All(IsEncodable) ? new string(letters) : "?";
    }
}
