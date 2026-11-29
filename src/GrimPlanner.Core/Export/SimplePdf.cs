using System.Globalization;
using System.Text;

namespace GrimPlanner.Core.Export;

/// <summary>A line of text on a PDF page: bold for headings, indented for details.</summary>
public sealed record PdfLine(string Text, bool Bold = false, float Size = 10f, int Indent = 0);

/// <summary>
/// Writes plain text documents (army lists, shopping lists) as PDF without a library: A4 pages, the
/// standard Helvetica fonts (no font embedding), long lines wrapped, new pages as needed. Text is
/// encoded as WinAnsi; characters outside it (ő, ű, …) become their closest Latin-1 letter or '?'.
/// </summary>
public static class SimplePdf
{
    private const float PageWidth = 595.28f;
    private const float PageHeight = 841.89f;
    private const float Margin = 50f;

    public static byte[] Write(string title, IEnumerable<PdfLine> lines)
    {
        var pages = Layout(lines.Prepend(new PdfLine(title, Bold: true, Size: 16f)).ToList());
        using var output = new MemoryStream();
        var offsets = new List<long>();
        void Object(string body)
        {
            offsets.Add(output.Position);
            WriteAscii(output, $"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        void StreamObject(byte[] content)
        {
            offsets.Add(output.Position);
            WriteAscii(output, $"{offsets.Count} 0 obj\n<< /Length {content.Length} >>\nstream\n");
            output.Write(content);
            WriteAscii(output, "\nendstream\nendobj\n");
        }

        WriteAscii(output, "%PDF-1.4\n%âãÏÓ\n");
        // 1 catalog, 2 pages, 3 regular font, 4 bold font, then a page and its content per page
        var pageIds = Enumerable.Range(0, pages.Count).Select(i => 5 + i * 2).ToList();
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object($"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(id => $"{id} 0 R"))}] /Count {pages.Count} >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        for (var p = 0; p < pages.Count; p++)
        {
            Object(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth:0.##} {PageHeight:0.##}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {pageIds[p] + 1} 0 R >>"));
            StreamObject(Content(pages[p], p + 1, pages.Count));
        }
        var xref = output.Position;
        WriteAscii(output, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            WriteAscii(output, $"{offset:D10} 00000 n \n");
        }
        WriteAscii(output, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>Wraps lines to the page width and breaks them into pages.</summary>
    private static List<List<(PdfLine Line, float Y)>> Layout(List<PdfLine> lines)
    {
        var pages = new List<List<(PdfLine, float)>> { new() };
        var y = PageHeight - Margin;
        foreach (var line in lines)
        {
            var width = PageWidth - 2 * Margin - line.Indent * 14f;
            foreach (var piece in Wrap(line.Text, line.Size, line.Bold, width))
            {
                var height = line.Size * 1.35f;
                if (y - height < Margin + 20)
                {
                    pages.Add(new List<(PdfLine, float)>());
                    y = PageHeight - Margin;
                }
                y -= height;
                pages[^1].Add((line with { Text = piece }, y));
            }
        }
        return pages;
    }

    private static IEnumerable<string> Wrap(string text, float size, bool bold, float width)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield return string.Empty;
            yield break;
        }
        var line = new StringBuilder();
        foreach (var whole in text.Replace('\t', ' ').Split(' '))
        {
            // a word wider than the line is cut into pieces that fit
            var word = whole;
            while (TextWidth(word, size, bold) > width && word.Length > 1)
            {
                var fit = Math.Max(1, (int)(width / (size * (bold ? 0.56f : 0.52f))));
                if (line.Length > 0)
                {
                    yield return line.ToString();
                    line.Clear();
                }
                yield return word[..Math.Min(fit, word.Length)];
                word = word[Math.Min(fit, word.Length)..];
            }
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && TextWidth(candidate, size, bold) > width)
            {
                yield return line.ToString();
                line.Clear().Append(word);
            }
            else
            {
                line.Clear().Append(candidate);
            }
        }
        yield return line.ToString();
    }

    /// <summary>Rough Helvetica width: average glyph widths are close enough for wrapping.</summary>
    private static float TextWidth(string text, float size, bool bold) => text.Length * size * (bold ? 0.56f : 0.52f);

    private static byte[] Content(List<(PdfLine Line, float Y)> page, int number, int count)
    {
        var content = new MemoryStream();
        foreach (var (line, y) in page)
        {
            var x = Margin + line.Indent * 14f;
            WriteAscii(content, string.Create(CultureInfo.InvariantCulture, $"BT /{(line.Bold ? "F2" : "F1")} {line.Size:0.##} Tf {x:0.##} {y:0.##} Td ("));
            content.Write(Escape(line.Text));
            WriteAscii(content, ") Tj ET\n");
        }
        if (count > 1)
        {
            WriteAscii(content, string.Create(CultureInfo.InvariantCulture, $"BT /F1 8 Tf {PageWidth / 2 - 10:0.##} {Margin / 2:0.##} Td ({number} / {count}) Tj ET\n"));
        }
        return content.ToArray();
    }

    /// <summary>WinAnsi bytes with PDF string escapes.</summary>
    private static byte[] Escape(string text)
    {
        var bytes = new List<byte>(text.Length);
        foreach (var c in text)
        {
            var b = ToWinAnsi(c);
            if (b is (byte)'(' or (byte)')' or (byte)'\\')
            {
                bytes.Add((byte)'\\');
            }
            bytes.Add(b);
        }
        return bytes.ToArray();
    }

    private static byte ToWinAnsi(char c)
    {
        if (c is >= ' ' and <= '~' || c is >= ' ' and <= 'ÿ')
        {
            return (byte)c;
        }
        return c switch
        {
            'ő' => (byte)'ö',
            'Ő' => (byte)'Ö',
            'ű' => (byte)'ü',
            'Ű' => (byte)'Ü',
            '–' => 0x96,
            '—' => 0x97,
            '‘' => 0x91,
            '’' => 0x92,
            '“' => 0x93,
            '”' => 0x94,
            '•' => 0x95,
            '…' => 0x85,
            '·' => 0xB7,
            '×' => 0xD7,
            '€' => 0x80,
            '‚' => 0x82,
            '„' => 0x84,
            '†' => 0x86,
            '‡' => 0x87,
            '‰' => 0x89,
            'Š' => 0x8A,
            '‹' => 0x8B,
            'Œ' => 0x8C,
            'Ž' => 0x8E,
            '™' => 0x99,
            'š' => 0x9A,
            '›' => 0x9B,
            'œ' => 0x9C,
            'ž' => 0x9E,
            'Ÿ' => 0x9F,
            '\t' => (byte)' ',
            _ => (byte)'?',
        };
    }

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes);
    }
}
