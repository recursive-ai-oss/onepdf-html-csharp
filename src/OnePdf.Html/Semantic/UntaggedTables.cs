using System.Globalization;
using OnePdf.Text;

namespace OnePdf.Html;

internal sealed partial class UntaggedBuilder
{
    /// <summary>
    /// Writes a table the detector found: header rows in <c>thead</c> (<c>th scope=col</c>, <c>colgroup</c> over several columns), a header column as
    /// <c>th scope=row</c>, the rest in <c>tbody</c>, spans as attributes. The cell text goes through the same run builder as paragraphs, so links and
    /// emphasis inside cells are kept.
    /// </summary>
    private void AddTable(PdfHtmlTable t) => FlowAdd(BuildTable(t), t.Bounds);

    private SNode BuildTable(PdfHtmlTable t)
    {
        var table = new SNode("table") { Table = t };
        if (t.IsRightToLeft)
        {
            table.Set("dir", "rtl");
        }

        SNode? head = null;
        SNode? body = null;
        foreach (IGrouping<int, PdfHtmlTableCell> row in t.Cells.GroupBy(static c => c.Row).OrderBy(static g => g.Key))
        {
            bool inHead = row.Key < t.HeaderRowCount;
            SNode section;
            if (inHead)
            {
                head ??= new SNode("thead");
                section = head;
            }
            else
            {
                body ??= new SNode("tbody");
                section = body;
            }

            var tr = new SNode("tr");
            foreach (PdfHtmlTableCell c in row.OrderBy(static c => c.Column))
            {
                var cell = new SNode(c.IsHeader ? "th" : "td");
                if (c.IsHeader)
                {
                    cell.Set("scope", inHead ? (c.ColumnSpan > 1 ? "colgroup" : "col") : "row");
                }

                if (c.ColumnSpan > 1)
                {
                    cell.Set("colspan", c.ColumnSpan.ToString(CultureInfo.InvariantCulture));
                }

                if (c.RowSpan > 1)
                {
                    cell.Set("rowspan", c.RowSpan.ToString(CultureInfo.InvariantCulture));
                }

                if (c.Words.Count > 0)
                {
                    FillRuns(cell, CellLines(c, t.IsRightToLeft), bold: false);
                }

                tr.Kids.Add(cell);
            }

            section.Kids.Add(tr);
        }

        if (head is not null)
        {
            table.Kids.Add(head);
        }

        if (body is not null)
        {
            table.Kids.Add(body);
        }

        return table;
    }

    /// <summary>The words of a cell as lines: a new line starts where the next word is no longer on the baseline of the last.</summary>
    private static List<PdfHtmlTextLine> CellLines(PdfHtmlTableCell cell, bool rtl)
    {
        var lines = new List<PdfHtmlTextLine>();
        var words = new List<PdfHtmlTextWord>();
        double top = 0;
        double bottom = 0;
        foreach (PdfHtmlTextWord w in cell.Words)
        {
            if (words.Count > 0)
            {
                double overlap = Math.Min(top, w.Bounds.Top) - Math.Max(bottom, w.Bounds.Bottom);
                if (overlap < 0.5 * Math.Min(top - bottom, w.Bounds.Top - w.Bounds.Bottom))
                {
                    lines.Add(Line(words, rtl));
                    words = [];
                }
            }

            if (words.Count == 0)
            {
                top = w.Bounds.Top;
                bottom = w.Bounds.Bottom;
            }
            else
            {
                top = Math.Max(top, w.Bounds.Top);
                bottom = Math.Min(bottom, w.Bounds.Bottom);
            }

            // A piece that the text layer cut from the word before it, with a real gap between them, was a word of its own ("神戸 2").
            PdfHtmlTextWord add = w;
            if (w.NoSpaceBefore && words.Count > 0)
            {
                PdfHtmlTextWord last = words[^1];
                double gap = Math.Max(w.Bounds.Left - last.Bounds.Right, last.Bounds.Left - w.Bounds.Right);
                if (gap > 0.18 * w.FontSize)
                {
                    add = new PdfHtmlTextWord(w.Text, w.Bounds, w.FontSize, w.IsVisible) { IsBold = w.IsBold, IsItalic = w.IsItalic, FontName = w.FontName, MarkedContentId = w.MarkedContentId };
                }
            }

            words.Add(add);
        }

        if (words.Count > 0)
        {
            lines.Add(Line(words, rtl));
        }

        return lines;

        static PdfHtmlTextLine Line(List<PdfHtmlTextWord> words, bool rtl)
        {
            double l = words.Min(static w => w.Bounds.Left);
            double b = words.Min(static w => w.Bounds.Bottom);
            double r = words.Max(static w => w.Bounds.Right);
            double t = words.Max(static w => w.Bounds.Top);
            return new PdfHtmlTextLine(words, new PdfRectangle(l, b, r, t), rtl ? PdfTextDirection.RightToLeft : PdfTextDirection.LeftToRight);
        }
    }

    /// <summary>
    /// Joins the table at the end of one page with its continuation: the rows of the second go into the first's body, without the header rows it repeats.
    /// Rows of the second that were taken for header rows but are not a repeat become body rows.
    /// </summary>
    internal static void MergeTables(SNode x, SNode y)
    {
        PdfHtmlTable a = x.Table!;
        PdfHtmlTable b = y.Table!;
        PdfHtmlTables.Continues(a, b, out int repeated);
        SNode? xBody = x.Kids.Find(static k => k.Tag == "tbody");
        if (xBody is null)
        {
            xBody = new SNode("tbody");
            x.Kids.Add(xBody);
        }

        SNode? yHead = y.Kids.Find(static k => k.Tag == "thead");
        SNode? yBody = y.Kids.Find(static k => k.Tag == "tbody");
        int cont = PdfHtmlTables.ContinuationRow(a, b, repeated);
        SNode? lastRow = cont >= 0 ? xBody.Kids.Count > 0 ? xBody.Kids[^1] : x.Kids.Find(static k => k.Tag == "thead")?.Kids[^1] : null;
        if (cont >= 0 && lastRow is not null)
        {
            // A row cut by the page break: the text of its second part goes into the cells of the first part.
            List<SNode> yRows = [.. yHead?.Kids ?? [], .. yBody?.Kids ?? []];
            SNode contRow = yRows[cont];
            List<PdfHtmlTableCell> aCells = [.. a.Cells.Where(c => c.Row == a.RowCount - 1).OrderBy(static c => c.Column)];
            List<PdfHtmlTableCell> bCells = [.. b.Cells.Where(c => c.Row == cont).OrderBy(static c => c.Column)];
            for (int i = 0; i < bCells.Count && i < contRow.Kids.Count; i++)
            {
                if (bCells[i].Text.Length == 0)
                {
                    continue;
                }

                int target = aCells.FindIndex(c => c.Column == bCells[i].Column);
                if (target < 0 || target >= lastRow.Kids.Count)
                {
                    continue;
                }

                SNode into = lastRow.Kids[target];
                List<SRun> runs = into.Runs ??= [];
                bool first = true;
                foreach (SRun r in contRow.Kids[i].Runs ?? [])
                {
                    if (first)
                    {
                        r.SpaceBefore = true;
                        first = false;
                    }

                    runs.Add(r);
                }
            }

            yHead?.Kids.Remove(contRow);
            yBody?.Kids.Remove(contRow);
        }

        if (yHead is not null)
        {
            for (int i = repeated; i < yHead.Kids.Count; i++)
            {
                SNode row = yHead.Kids[i];
                foreach (SNode cell in row.Kids)
                {
                    if (cell.Tag == "th")
                    {
                        cell.Tag = "td";
                        cell.Attrs?.RemoveAll(static p => p.Name == "scope");
                    }
                }

                xBody.Kids.Add(row);
            }
        }

        if (yBody is not null)
        {
            xBody.Kids.AddRange(yBody.Kids);
        }

        if (a.HeaderRowCount == 0 && repeated > 0 && xBody.Kids.Count >= repeated)
        {
            // The earlier part's header was not recognised; the repeat on the later page shows its first rows are header rows.
            var thead = new SNode("thead");
            for (int i = 0; i < repeated; i++)
            {
                SNode row = xBody.Kids[0];
                xBody.Kids.RemoveAt(0);
                foreach (SNode cell in row.Kids)
                {
                    cell.Tag = "th";
                    string span = cell.Attrs?.Find(static p => p.Name == "colspan").Value ?? string.Empty;
                    cell.Set("scope", span.Length > 0 ? "colgroup" : "col");
                }

                thead.Kids.Add(row);
            }

            x.Kids.Insert(0, thead);
        }

        x.Table = PdfHtmlTables.Merge(a, b, repeated);
    }
}
