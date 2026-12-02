using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>Writes a detected table as a <c>table</c> element: header rows in <c>thead</c> with <c>th scope=col</c>, a header column as <c>th scope=row</c>, spans as attributes.</summary>
internal static class TableHtml
{
    /// <summary>Appends the table under <paramref name="parent"/>. <paramref name="hrefOf"/> says where a word's link leads (null for none); links never leave the cell.</summary>
    internal static MutableNode Render(HtmlBuilder b, MutableNode parent, PdfHtmlTable t, Func<PdfHtmlTextWord, string?>? hrefOf = null)
    {
        MutableNode table = b.Add(parent, "table");
        if (t.IsRightToLeft)
        {
            table.SetAttribute("dir", "rtl");
        }

        MutableNode? head = null;
        MutableNode? body = null;
        foreach (IGrouping<int, PdfHtmlTableCell> row in t.Cells.GroupBy(static c => c.Row).OrderBy(static g => g.Key))
        {
            bool inHead = row.Key < t.HeaderRowCount;
            MutableNode section;
            if (inHead)
            {
                section = head ??= b.Add(table, "thead");
            }
            else
            {
                section = body ??= b.Add(table, "tbody");
            }

            MutableNode tr = b.Add(section, "tr");
            foreach (PdfHtmlTableCell c in row.OrderBy(static c => c.Column))
            {
                MutableNode cell = b.Add(tr, c.IsHeader ? "th" : "td");
                if (c.IsHeader)
                {
                    cell.SetAttribute("scope", inHead ? (c.ColumnSpan > 1 ? "colgroup" : "col") : "row");
                }

                if (c.ColumnSpan > 1)
                {
                    cell.SetAttribute("colspan", c.ColumnSpan.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                if (c.RowSpan > 1)
                {
                    cell.SetAttribute("rowspan", c.RowSpan.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                AddText(b, cell, c, hrefOf);
            }
        }

        return table;
    }

    private static void AddText(HtmlBuilder b, MutableNode cell, PdfHtmlTableCell c, Func<PdfHtmlTextWord, string?>? hrefOf)
    {
        if (hrefOf is null || c.Words.Count == 0)
        {
            if (c.Text.Length > 0)
            {
                b.AddText(cell, c.Text);
            }

            return;
        }

        var text = new System.Text.StringBuilder();
        string? current = null;
        MutableNode target = cell;
        bool first = true;
        foreach (PdfHtmlTextWord w in c.Words)
        {
            string? href = hrefOf(w);
            if (!first && href != current)
            {
                // The space between a link and what follows is outside the anchor.
                text.Append(' ');
            }

            if (first || href != current)
            {
                if (text.Length > 0)
                {
                    b.AddText(target, text.ToString());
                    text.Clear();
                }

                target = href is null ? cell : b.Add(cell, "a", ("href", href), ("rel", "noopener noreferrer"));
                current = href;
            }
            else
            {
                text.Append(' ');
            }

            text.Append(w.Text);
            first = false;
        }

        if (text.Length > 0)
        {
            b.AddText(target, text.ToString());
        }
    }
}
