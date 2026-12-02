using System.Globalization;
using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>
/// Finds the tables of one page. Ruled tables come from rules that form a grid; unruled and partly ruled tables from the way words line up. Both go through
/// the same last step, which decides the header and refuses layouts that only look like tables. All the thresholds are constants of this class and its
/// partial files; they are in points or in multiples of the font size, and nothing depends on the culture or the order of threads.
/// </summary>
internal sealed partial class TableDetector
{
    /// <summary>Pages with more words than this are not searched for tables.</summary>
    private const int MaxWords = 60_000;

    /// <summary>Most tables one page may yield.</summary>
    private const int MaxTables = 400;

    /// <summary>A gap wider than this many font sizes ends a cell. Spaces between words are about a quarter of the size; justified text stays well under this.</summary>
    private const double CellGapEm = 0.75;

    private readonly PdfHtmlPageAnalysis _a;
    private readonly List<TableWord> _words = [];
    private readonly double _pageW;
    private readonly double _pageH;
    private TableRulings? _rulings;

    private TableDetector(PdfHtmlPageAnalysis a)
    {
        _a = a;
        _pageW = a.Width;
        _pageH = a.Height;
        Collect();
    }

    /// <summary>The tables of a page in reading order of their top edges. Cheap on pages without table-like text: the page is not interpreted again for rules unless rows of separate cells are there.</summary>
    internal static IReadOnlyList<PdfHtmlTable> Detect(PdfHtmlPageAnalysis analysis)
    {
        if (analysis.Text.Origin == PdfHtmlTextOrigin.Recognized && analysis.Text.Blocks.Count == 0)
        {
            return [];
        }

        var d = new TableDetector(analysis);
        if (d._words.Count < 6 || d._words.Count > MaxWords)
        {
            return [];
        }

        List<TableRow> rows = BuildRows(d._words);
        foreach (TableRow r in rows)
        {
            Split(r);
        }

        int multi = 0;
        foreach (TableRow r in rows)
        {
            if (r.Segs.Count >= 2)
            {
                multi++;
            }
        }

        if (multi < 2)
        {
            return [];
        }

        d.AssignBold();
        d.EnsureRulings();

        var grids = new List<Grid>();
        d.FindRuled(grids);
        var used = new HashSet<TableWord>();
        foreach (Grid g in grids)
        {
            foreach (GridCell c in g.Cells)
            {
                foreach (TableWord w in c.Words)
                {
                    used.Add(w);
                }
            }
        }

        List<TableWord> rest = used.Count == 0 ? d._words : [.. d._words.Where(w => !used.Contains(w))];
        List<TableRow> rows2 = used.Count == 0 ? rows : BuildRows(rest);
        if (used.Count > 0)
        {
            foreach (TableRow r in rows2)
            {
                Split(r);
            }
        }

        d.FindUnruled(rows2, grids);

        var tables = new List<PdfHtmlTable>();
        foreach (Grid g in grids)
        {
            PdfHtmlTable? t = d.Finish(g);
            if (t is not null)
            {
                tables.Add(t);
                if (tables.Count >= MaxTables)
                {
                    break;
                }
            }
        }

        tables.Sort(static (x, y) => y.Bounds.Top.CompareTo(x.Bounds.Top) is var c and not 0 ? c : x.Bounds.Left.CompareTo(y.Bounds.Left));
        return tables;
    }

    // ---------------------------------------------------------------- words, rows, segments

    private void Collect()
    {
        int seq = 0;
        int lineId = 0;
        foreach (PdfHtmlTextBlock block in _a.Text.Blocks)
        {
            bool running = block.Role is PdfTextRole.Header or PdfTextRole.Footer;
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                lineId++;
                if (line.IsVertical)
                {
                    continue;
                }

                bool rtl = line.Direction == PdfTextDirection.RightToLeft;
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    PdfRectangle b = w.Bounds;
                    if (!w.IsVisible || w.Text.Length == 0 || !double.IsFinite(b.Left + b.Right + b.Top + b.Bottom) || b.Right < b.Left || b.Top < b.Bottom)
                    {
                        continue;
                    }

                    if (_words.Count > MaxWords)
                    {
                        return;
                    }

                    _words.Add(new TableWord(w, seq++, lineId, rtl, false, running));
                }
            }
        }
    }

    /// <summary>Marks the words set in a bold face. The words of the text layer share their boxes with the layer's own words, so the type is looked up by box.</summary>
    private void AssignBold()
    {
        if (_a.Text.Origin != PdfHtmlTextOrigin.TextLayer)
        {
            return;
        }

        PdfPageText layer = _a.TextLayer;
        IReadOnlyList<PdfTextGlyph> glyphs = layer.Glyphs;
        if (glyphs.Count == 0)
        {
            return;
        }

        var bold = new Dictionary<(double, double, double, double), bool>();
        foreach (PdfTextBlock b in layer.Blocks)
        {
            foreach (PdfTextLine l in b.Lines)
            {
                foreach (PdfTextWord w in l.Words)
                {
                    IReadOnlyList<int> gi = w.GlyphIndices;
                    if (gi.Count == 0 || gi[0] < 0 || gi[0] >= glyphs.Count)
                    {
                        continue;
                    }

                    PdfTextGlyph g = glyphs[gi[0]];
                    bold[(w.Bounds.Left, w.Bounds.Bottom, w.Bounds.Right, w.Bounds.Top)] = IsBold(g);
                }
            }
        }

        foreach (TableWord w in _words)
        {
            if (bold.TryGetValue((w.L, w.B, w.R, w.T), out bool v))
            {
                w.Bold = v;
            }
        }
    }

    private static bool IsBold(PdfTextGlyph g)
    {
        if (g.RenderMode == 2)
        {
            return true;
        }

        string? n = g.FontName;
        if (n is null)
        {
            return false;
        }

        return n.Contains("Bold", StringComparison.OrdinalIgnoreCase) || n.Contains("Black", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Heavy", StringComparison.OrdinalIgnoreCase) || n.Contains("Semibold", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Demi", StringComparison.OrdinalIgnoreCase) || n.EndsWith("-Bd", StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureRulings()
    {
        if (_rulings is not null)
        {
            return;
        }

        var r = new TableRulings(_pageH);
        try
        {
            _a.DisplayList.Replay(r, null);
        }
        catch (Exception e) when (e is PdfFormatException or PdfLimitException)
        {
            // A page that cannot be interpreted again still has its words; tables are then found from them alone.
            _a.DiagnosticList.Add(new PdfHtmlDiagnostic(PdfSeverity.Warning, PdfHtmlDiagnosticSource.Converter, _a.PageIndex, "table-rules-unavailable", "the page's drawing could not be read, so tables are found from the text alone"));
        }

        _rulings = r;
    }

    /// <summary>
    /// Groups words into baselines: a word joins the row above it when their vertical extents overlap by most of the smaller one, so a superscript stays
    /// on its line and the next line does not join it. Rows come top to bottom, words left to right.
    /// </summary>
    internal static List<TableRow> BuildRows(List<TableWord> words)
    {
        var sorted = new List<TableWord>(words);
        sorted.Sort(static (a, b) =>
        {
            int c = b.Cy.CompareTo(a.Cy);
            return c != 0 ? c : a.L.CompareTo(b.L);
        });

        var rows = new List<TableRow>();
        TableRow? cur = null;
        foreach (TableWord w in sorted)
        {
            if (cur is not null)
            {
                double overlap = Math.Min(cur.Top, w.T) - Math.Max(cur.Bottom, w.B);
                double smaller = Math.Min(cur.Top - cur.Bottom, w.Height);
                if (overlap >= 0.6 * smaller)
                {
                    cur.Words.Add(w);
                    cur.Bottom = Math.Min(cur.Bottom, w.B);
                    cur.Top = Math.Max(cur.Top, w.T);
                    continue;
                }
            }

            cur = new TableRow(w.Cy, w.Size) { Bottom = w.B, Top = w.T };
            cur.Words.Add(w);
            rows.Add(cur);
        }

        foreach (TableRow r in rows)
        {
            r.Words.Sort(static (a, b) => a.L.CompareTo(b.L));
            double sum = 0;
            double cy = 0;
            foreach (TableWord w in r.Words)
            {
                sum += w.Size;
                cy += w.Cy;
            }

            r.Size = sum / r.Words.Count;
            r.Cy = cy / r.Words.Count;
        }

        return rows;
    }

    /// <summary>Cuts a row into cell candidates at gaps wider than <see cref="CellGapEm"/> font sizes.</summary>
    internal static void Split(TableRow row)
    {
        row.Segs = [];
        TableSeg? seg = null;
        double maxR = double.MinValue;
        double prevSize = 0;
        foreach (TableWord w in row.Words)
        {
            double gap = w.L - maxR;
            if (seg is null || (gap > CellGapEm * Math.Max(prevSize, w.Size) && gap > 2))
            {
                seg = new TableSeg();
                row.Segs.Add(seg);
            }

            seg.Add(w);
            maxR = Math.Max(maxR, w.R);
            prevSize = w.Size;
        }
    }

    // ---------------------------------------------------------------- the last step: header, refusals, the public table

    private PdfHtmlTable? Finish(Grid g)
    {
        if (g.Rows < 2 || g.Cols < 2 || g.Cells.Count == 0)
        {
            return null;
        }

        var at = new GridCell?[g.Rows, g.Cols];
        foreach (GridCell c in g.Cells)
        {
            for (int r = c.Row; r < c.Row + c.RowSpan && r < g.Rows; r++)
            {
                for (int k = c.Col; k < c.Col + c.ColSpan && k < g.Cols; k++)
                {
                    at[r, k] ??= c;
                }
            }
        }

        // Each cell's words in reading order, and its text.
        var texts = new Dictionary<GridCell, string>();
        var ordered = new Dictionary<GridCell, List<TableWord>>();
        foreach (GridCell c in g.Cells)
        {
            List<TableWord> w = OrderWords(c.Words);
            ordered[c] = w;
            texts[c] = JoinText(w);
        }

        bool rtl = IsRightToLeft(g);
        int headerRows = DetectHeaderRows(g, at, texts, ordered);
        int headerCols = DetectHeaderColumns(g, headerRows, ordered);

        if (!Accept(g, at, texts, ordered, headerRows))
        {
            return null;
        }

        // Header rows may need spans the finder could not see in unruled text.
        if (!g.Ruled && headerRows > 0)
        {
            InferHeaderSpans(g, at, headerRows);
        }

        if (!g.Ruled)
        {
            InferBodyRowSpans(g, at, headerRows);
        }

        return Build(g, headerRows, headerCols, rtl, texts, ordered);
    }

    private PdfHtmlTable Build(Grid g, int headerRows, int headerCols, bool rtl, Dictionary<GridCell, string> texts, Dictionary<GridCell, List<TableWord>> ordered)
    {
        // Cells are re-read after span inference: spans changed, and empty positions are filled with empty cells.
        var occupied = new bool[g.Rows, g.Cols];
        var cells = new List<PdfHtmlTableCell>(g.Rows * g.Cols);
        var primary = new GridCell?[g.Rows, g.Cols];
        foreach (GridCell c in g.Cells.OrderBy(static c => c.Row).ThenBy(static c => c.Col))
        {
            primary[c.Row, c.Col] = c;
            for (int r = c.Row; r < Math.Min(g.Rows, c.Row + c.RowSpan); r++)
            {
                for (int k = c.Col; k < Math.Min(g.Cols, c.Col + c.ColSpan); k++)
                {
                    occupied[r, k] = true;
                }
            }
        }

        for (int r = 0; r < g.Rows; r++)
        {
            for (int k = 0; k < g.Cols; k++)
            {
                GridCell? c = primary[r, k];
                if (c is null)
                {
                    if (!occupied[r, k])
                    {
                        c = new GridCell { Row = r, Col = k };
                        occupied[r, k] = true;
                        primary[r, k] = c;
                    }
                    else
                    {
                        continue;
                    }
                }

                int rs = Math.Min(c.RowSpan, g.Rows - c.Row);
                int cs = Math.Min(c.ColSpan, g.Cols - c.Col);
                bool header = c.Row < headerRows || (headerCols > 0 && c.Col == 0 && c.Row >= headerRows);
                List<TableWord> words = ordered.TryGetValue(c, out List<TableWord>? ow) ? ow : [];
                string text = texts.TryGetValue(c, out string? tx) ? tx : string.Empty;
                double l = g.ColL[c.Col];
                double rr = g.ColR[c.Col + cs - 1];
                double t = g.RowT[c.Row];
                double b = g.RowB[c.Row + rs - 1];
                int col = rtl ? g.Cols - c.Col - cs : c.Col;
                cells.Add(new PdfHtmlTableCell(c.Row, col, rs, cs, new PdfRectangle(Math.Min(l, rr), Math.Min(t, b), Math.Max(l, rr), Math.Max(t, b)), header, text, [.. words.Select(static w => w.Source)]));
            }
        }

        var cols = new (double, double)[g.Cols];
        for (int k = 0; k < g.Cols; k++)
        {
            cols[rtl ? g.Cols - 1 - k : k] = (g.ColL[k], g.ColR[k]);
        }

        (bool top, bool bottom) = PageEdges(g);
        return new PdfHtmlTable(new PdfRectangle(g.L, g.B, g.R, g.T), g.Rows, g.Cols, cells, headerRows, headerCols, g.Ruled, rtl, cols, top, bottom);
    }

    /// <summary>Whether nothing but running heads stands above the table and nothing but running feet below it (the outer tenth of the page counts as head and foot).</summary>
    private (bool Top, bool Bottom) PageEdges(Grid g)
    {
        bool top = true;
        bool bottom = true;
        double headZone = _pageH * 0.9;
        double footZone = _pageH * 0.1;
        foreach (TableWord w in _words)
        {
            if (w.Cx >= g.L - 1 && w.Cx <= g.R + 1 && w.Cy <= g.T + 1 && w.Cy >= g.B - 1)
            {
                continue;
            }

            if (w.Running)
            {
                continue;
            }

            if (w.Cy > g.T && w.Cy < headZone && (w.Cx >= g.L - 2 && w.Cx <= g.R + 2))
            {
                top = false;
            }

            if (w.Cy < g.B && w.Cy > footZone && (w.Cx >= g.L - 2 && w.Cx <= g.R + 2))
            {
                bottom = false;
            }
        }

        return (top, bottom);
    }

    private static bool IsRightToLeft(Grid g)
    {
        int rtl = 0;
        int all = 0;
        foreach (GridCell c in g.Cells)
        {
            foreach (TableWord w in c.Words)
            {
                all++;
                if (w.Rtl)
                {
                    rtl++;
                }
            }
        }

        return all > 0 && rtl * 2 > all;
    }

    // ---------------------------------------------------------------- text of a cell

    /// <summary>Words of one cell top to bottom; within a line, the words of each source line stay in their logical order and the source lines go left to right (right to left for right-to-left text).</summary>
    internal static List<TableWord> OrderWords(List<TableWord> words)
    {
        if (words.Count <= 1)
        {
            return [.. words];
        }

        var byY = new List<TableWord>(words);
        byY.Sort(static (a, b) => b.Cy.CompareTo(a.Cy));
        var result = new List<TableWord>(words.Count);
        int i = 0;
        while (i < byY.Count)
        {
            double top = byY[i].T;
            double bottom = byY[i].B;
            int j = i + 1;
            while (j < byY.Count)
            {
                double overlap = Math.Min(top, byY[j].T) - Math.Max(bottom, byY[j].B);
                if (overlap < 0.6 * Math.Min(top - bottom, byY[j].Height))
                {
                    break;
                }

                top = Math.Max(top, byY[j].T);
                bottom = Math.Min(bottom, byY[j].B);
                j++;
            }

            var line = byY.GetRange(i, j - i);
            bool rtl = line.Count(static w => w.Rtl) * 2 > line.Count;
            var groups = line.GroupBy(static w => w.LineId).Select(static g => g.OrderBy(static w => w.Seq).ToList()).ToList();
            groups.Sort((a, b) => rtl ? b.Max(static w => w.Cx).CompareTo(a.Max(static w => w.Cx)) : a.Min(static w => w.Cx).CompareTo(b.Min(static w => w.Cx)));
            foreach (List<TableWord> grp in groups)
            {
                result.AddRange(grp);
            }

            i = j;
        }

        return result;
    }

    private static string JoinText(List<TableWord> words)
    {
        if (words.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(' ', words.Select(static w => w.Text));
    }

    // ---------------------------------------------------------------- small helpers

    internal static bool IsNumeric(string text)
    {
        bool digit = false;
        foreach (char ch in text)
        {
            if (char.IsDigit(ch))
            {
                digit = true;
            }
            else if (!(ch is '.' or ',' or '%' or '$' or '€' or '£' or '¥' or '+' or '-' or '−' or '–' or '(' or ')' or ' ' or '\u00a0' or '/' or ':' or '\''))
            {
                return false;
            }
        }

        return digit;
    }

    internal static double Median(List<double> v)
    {
        if (v.Count == 0)
        {
            return 0;
        }

        v.Sort();
        int n = v.Count;
        return n % 2 == 1 ? v[n / 2] : (v[(n / 2) - 1] + v[n / 2]) / 2;
    }

    internal static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
