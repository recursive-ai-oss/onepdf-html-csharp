using System.Text;

namespace OnePdf.Html.Tests;

/// <summary>A link annotation on a generated page: its area and the raw PDF text of its action or destination entries (for example <c>/A &lt;&lt; /S /URI /URI (https://example.org) &gt;&gt;</c>).</summary>
internal sealed record MiniLink(double X, double Y, double W, double H, string Entries);

/// <summary>A generated page: lines of text at 14 pt, 20 pt apart from y = 740 down, and links.</summary>
internal sealed record MiniPage(string[] Lines, MiniLink[]? Links = null);

/// <summary>Writes small, valid PDFs for tests: Helvetica text, link annotations and a flat outline.</summary>
internal static class MiniPdf
{
    internal static byte[] Build(MiniPage[] pages, (string Title, int Page)[]? outline = null, string? lang = null, string? title = null)
    {
        // Object numbers: 1 catalog, 2 page tree, 3 font, 4 info, then per page: page, content, annotations; then the outline.
        var objs = new List<string>();
        void Set(int n, string body)
        {
            while (objs.Count < n)
            {
                objs.Add(string.Empty);
            }

            objs[n - 1] = body;
        }

        int next = 5;
        var pageNums = new int[pages.Length];
        var kids = new StringBuilder();
        for (int p = 0; p < pages.Length; p++)
        {
            pageNums[p] = next;
            kids.Append(next).Append(" 0 R ");
            next += 2 + (pages[p].Links?.Length ?? 0);
        }

        for (int p = 0; p < pages.Length; p++)
        {
            int pn = pageNums[p];
            var content = new StringBuilder("BT /F1 14 Tf\n");
            double y = 740;
            foreach (string line in pages[p].Lines)
            {
                content.Append("1 0 0 1 72 ").Append(y).Append(" Tm (").Append(Escape(line)).Append(") Tj\n");
                y -= 20;
            }

            content.Append("ET\n");
            var annots = new StringBuilder();
            MiniLink[] links = pages[p].Links ?? [];
            for (int k = 0; k < links.Length; k++)
            {
                int an = pn + 2 + k;
                annots.Append(an).Append(" 0 R ");
                MiniLink l = links[k];
                Set(an, $"<< /Type /Annot /Subtype /Link /Rect [{l.X} {l.Y} {l.X + l.W} {l.Y + l.H}] /Border [0 0 0] {l.Entries.Replace("{P0}", pageNums[0] + " 0 R").Replace("{P1}", (pageNums.Length > 1 ? pageNums[1] : pageNums[0]) + " 0 R")} >>");
            }

            Set(pn, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {pn + 1} 0 R" + (links.Length > 0 ? $" /Annots [{annots}]" : string.Empty) + " >>");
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
        Set(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Set(4, title is null ? "<< >>" : $"<< /Title ({Escape(title)}) >>");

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
            sb.Append(o.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size ").Append(objs.Count + 1).Append(" /Root 1 0 R /Info 4 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
}
