using System.Globalization;
using System.Text;

namespace OnePdf.Html.Tests;

/// <summary>A piece of text on a generated page: where it starts, its size, its font (a Helvetica, Courier or Times face by name) and the text.</summary>
internal sealed record StyleText(double X, double Y, double Size, string Font, string Text);

/// <summary>A picture on a generated page: a 2x2 grey image drawn in the box. <paramref name="Other"/> draws a second image object instead of the shared one.</summary>
internal sealed record StyleImage(double X, double Y, double W, double H, bool Other = false);

/// <summary>A generated page: text, pictures and link annotations (see <see cref="MiniLink"/>).</summary>
internal sealed record StylePage(StyleText[] Texts, StyleImage[]? Images = null, MiniLink[]? Links = null);

/// <summary>
/// Writes small, valid PDFs whose text has the sizes, weights, faces and places a test wants (headings, lists, columns, footnotes, running heads).
/// Fonts: <c>Helvetica</c>, <c>Helvetica-Bold</c>, <c>Helvetica-Oblique</c>, <c>Courier</c>, <c>Times-Roman</c>.
/// </summary>
internal static class StylePdf
{
    private static readonly string[] Fonts = ["Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Courier", "Times-Roman"];

    internal static byte[] Build(StylePage[] pages, (string Title, int Page)[]? outline = null, string? lang = null)
    {
        var objs = new List<string>();
        void Set(int n, string body)
        {
            while (objs.Count < n)
            {
                objs.Add(string.Empty);
            }

            objs[n - 1] = body;
        }

        // 1 catalog, 2 page tree, 3..7 fonts, 8 picture, then per page: page, content, annotations; then the outline.
        int next = 9;
        var pageNums = new int[pages.Length];
        var kids = new StringBuilder();
        for (int p = 0; p < pages.Length; p++)
        {
            pageNums[p] = next;
            kids.Append(next).Append(" 0 R ");
            next += 2 + (pages[p].Links?.Length ?? 0);
        }

        int otherImage = next + (outline is { Length: > 0 } ? 1 + outline.Length : 0);
        string fontRes = string.Join(' ', Fonts.Select((_, i) => $"/F{i + 1} {3 + i} 0 R"));
        for (int p = 0; p < pages.Length; p++)
        {
            int pn = pageNums[p];
            var content = new StringBuilder();
            foreach (StyleText t in pages[p].Texts)
            {
                int f = Array.IndexOf(Fonts, t.Font);
                if (f < 0)
                {
                    throw new ArgumentException("unknown font " + t.Font);
                }

                content.Append("BT /F").Append(f + 1).Append(' ').Append(N(t.Size)).Append(" Tf 1 0 0 1 ").Append(N(t.X)).Append(' ').Append(N(t.Y)).Append(" Tm (").Append(Escape(t.Text)).Append(") Tj ET\n");
            }

            foreach (StyleImage im in pages[p].Images ?? [])
            {
                content.Append("q ").Append(N(im.W)).Append(" 0 0 ").Append(N(im.H)).Append(' ').Append(N(im.X)).Append(' ').Append(N(im.Y)).Append(im.Other ? " cm /Im2 Do Q\n" : " cm /Im1 Do Q\n");
            }

            var annots = new StringBuilder();
            MiniLink[] links = pages[p].Links ?? [];
            for (int k = 0; k < links.Length; k++)
            {
                int an = pn + 2 + k;
                annots.Append(an).Append(" 0 R ");
                MiniLink l = links[k];
                Set(an, $"<< /Type /Annot /Subtype /Link /Rect [{N(l.X)} {N(l.Y)} {N(l.X + l.W)} {N(l.Y + l.H)}] /Border [0 0 0] {l.Entries.Replace("{P0}", pageNums[0] + " 0 R", StringComparison.Ordinal).Replace("{P1}", (pageNums.Length > 1 ? pageNums[1] : pageNums[0]) + " 0 R", StringComparison.Ordinal)} >>");
            }

            Set(pn, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << {fontRes} >> /XObject << /Im1 8 0 R /Im2 {otherImage} 0 R >> >> /Contents {pn + 1} 0 R" + (links.Length > 0 ? $" /Annots [{annots}]" : string.Empty) + " >>");
            Set(pn + 1, $"<< /Length {content.Length} >>\nstream\n{content}endstream");
        }

        string outlines = string.Empty;
        if (outline is { Length: > 0 })
        {
            int first = next;
            Set(next, $"<< /Type /Outlines /First {first + 1} 0 R /Last {first + outline.Length} 0 R /Count {outline.Length} >>");
            for (int i = 0; i < outline.Length; i++)
            {
                int on = first + 1 + i;
                string links = (i > 0 ? $" /Prev {on - 1} 0 R" : string.Empty) + (i < outline.Length - 1 ? $" /Next {on + 1} 0 R" : string.Empty);
                Set(on, $"<< /Title ({Escape(outline[i].Title)}) /Parent {first} 0 R /Dest [{pageNums[outline[i].Page]} 0 R /Fit]{links} >>");
            }

            outlines = $" /Outlines {first} 0 R";
            next = first + 1 + outline.Length;
        }

        Set(1, "<< /Type /Catalog /Pages 2 0 R" + outlines + (lang is null ? string.Empty : $" /Lang ({lang})") + " >>");
        Set(2, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Length} >>");
        for (int i = 0; i < Fonts.Length; i++)
        {
            Set(3 + i, $"<< /Type /Font /Subtype /Type1 /BaseFont /{Fonts[i]} /Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [144 /arrowright] >> >>");
        }

        Set(8, "<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length 4 >>\nstream\n\u0000\u0080\u00C0\u00FF\nendstream");

        Set(otherImage, "<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length 4 >>\nstream\n\u00FF\u00C0\u0080\u0000\nendstream");

        var sb = new StringBuilder("%PDF-1.7\n");
        var offsets = new int[objs.Count];
        for (int i = 0; i < objs.Count; i++)
        {
            offsets[i] = sb.Length;
            sb.Append(i + 1).Append(" 0 obj\n").Append(objs[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append(objs.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (int o in offsets)
        {
            sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size ").Append(objs.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    /// <summary>Lines of one face and size, <paramref name="pitch"/> points apart going down from <paramref name="y"/>, as a list of texts.</summary>
    internal static IEnumerable<StyleText> Lines(double x, double y, double size, double pitch, string font, params string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            yield return new StyleText(x, y - (i * pitch), size, font, lines[i]);
        }
    }

    private static string N(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Escape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal).Replace("\u2192", "\\220", StringComparison.Ordinal);
}
