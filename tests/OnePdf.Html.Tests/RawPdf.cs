using System.Globalization;
using System.Text;

namespace OnePdf.Html.Tests;

/// <summary>Writes one-page PDFs from a content stream, a resource dictionary and extra objects, for the fixed-layout construct tests.</summary>
internal static class RawPdf
{
    /// <summary>The body of a stream object: its dictionary entries plus the data.</summary>
    internal static string Stream(string dictionaryEntries, string data) =>
        $"<< {dictionaryEntries} /Length {Encoding.Latin1.GetByteCount(data)} >>\nstream\n{data}\nendstream";

    /// <summary>
    /// A PDF of one page of the given size. <paramref name="objects"/> are the bodies of objects 5, 6, 7 and so on, which the resources can name
    /// (for example <c>/XObject &lt;&lt; /Im1 5 0 R &gt;&gt;</c>).
    /// </summary>
    internal static byte[] Build(string content, string resources, double width = 200, double height = 200, params string[] objects)
    {
        var bodies = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << {resources} >> /Contents 4 0 R >>"),
            Stream(string.Empty, content),
        };
        bodies.AddRange(objects);

        return Assemble(bodies);
    }

    /// <summary>
    /// A PDF with one page per text: each page shows its text in Helvetica and a small RGB picture, so fixed-layout output has an asset on every page.
    /// </summary>
    internal static byte[] PagesWithPicture(params string[] texts)
    {
        var bodies = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            string.Empty,
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode", "FF0000 00FF00 0000FF FFFF00>"),
        };
        var kids = new StringBuilder();
        for (int i = 0; i < texts.Length; i++)
        {
            int page = 5 + (i * 2);
            kids.Append(page).Append(" 0 R ");
            bodies.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 4 0 R >> >> /Contents {page + 1} 0 R >>");
            bodies.Add(Stream(string.Empty, $"q 60 0 0 60 20 20 cm /Im1 Do Q BT /F1 14 Tf 20 150 Td ({texts[i]}) Tj ET"));
        }

        bodies[1] = $"<< /Type /Pages /Kids [{kids}] /Count {texts.Length} >>";
        return Assemble(bodies);
    }

    internal static byte[] Assemble(List<string> bodies)
    {
        var sb = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < bodies.Count; i++)
        {
            offsets.Add(Encoding.Latin1.GetByteCount(sb.ToString()));
            sb.Append(i + 1).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append("xref\n0 ").Append(bodies.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (int o in offsets)
        {
            sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size ").Append(bodies.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    /// <summary>The fixed-layout HTML of a one-page PDF.</summary>
    internal static string Fixed(byte[] pdf, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        using var ms = new MemoryStream();
        using (var sink = new PdfHtmlStreamSink(ms))
        {
            c.ConvertTo(sink);
        }

        diagnostics = [.. c.Diagnostics];
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    internal static string Fixed(byte[] pdf) => Fixed(pdf, out _);
}
