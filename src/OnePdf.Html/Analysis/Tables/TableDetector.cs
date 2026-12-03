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

    /// <summary>The gap, in font sizes, at which two numbers that are not one number are taken for two cells.</summary>
    private const double NumberGapEm = 0.2;

    /// <summary>A block of at least this many lines can be running text.</summary>
    private const int ProseLines = 4;

    /// <summary>A block whose lines have at least this many words (the median) is running text.</summary>
    private const int ProseWords = 7;

    private const int MaxRecognisedRows = 2000;

    private const int MaxRecognisedColumns = 64;

    /// <summary>Fewest words running in one sideways direction for the page to be searched for tables in that direction.</summary>
    private const int MinTurnedWords = 6;

    private readonly PdfHtmlPageAnalysis _a;
    private readonly TableFrame _frame;
    private readonly PageRulings _pageRulings;
    private readonly List<TableWord> _words = [];
    private readonly double _pageH;
    private TableRulings? _rulings;
    private readonly List<PdfRectangle> _formBoxes = [];

    /// <summary>The page's rules in page space, read once for every frame the page is searched in.</summary>
    private sealed class PageRulings
    {
        internal TableRulings? Value { get; set; }
    }

    private TableDetector(PdfHtmlPageAnalysis a, TableFrame frame, PageRulings pageRulings)
    {
        _a = a;
        _frame = frame;
        _pageRulings = pageRulings;
        _pageH = frame.Height;
        Collect();
    }

    /// <summary>What the table finder made of a page: its tables, and the boxes of the grids it refused as forms.</summary>
    internal sealed record TableScan(IReadOnlyList<PdfHtmlTable> Tables, IReadOnlyList<PdfRectangle> FormBoxes);

    /// <summary>
    /// The tables of a page in reading order of their top edges. Cheap on pages without table-like text: the page is not interpreted again for rules unless rows of separate cells are there.
    /// Text that runs sideways on the displayed page (a page turned by <c>/Rotate</c>, a wide table drawn along the long edge) is searched in a frame turned to read it,
    /// one frame per direction the text runs in; upright text is searched exactly as if nothing else were on the page.
    /// </summary>
    internal static TableScan Detect(PdfHtmlPageAnalysis analysis)
    {
        if (analysis.Text.Origin == PdfHtmlTextOrigin.Recognized && analysis.Text.Blocks.Count == 0)
        {
            return new TableScan([], []);
        }

        var pageRulings = new PageRulings();
        var tables = new List<PdfHtmlTable>();
        var formBoxes = new List<PdfRectangle>();
        var turns = new int[4];
        foreach (PdfHtmlTextBlock block in analysis.Text.Blocks)
        {
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    turns[w.Turn & 3]++;
                }
            }
        }

        for (int turn = 0; turn < 4; turn++)
        {
            if (turn != 0 && turns[turn] < MinTurnedWords)
            {
                continue;
            }

            var d = new TableDetector(analysis, new TableFrame(turn, analysis.Width, analysis.Height), pageRulings);
            d.Run(tables);
            formBoxes.AddRange(d._formBoxes);
            if (tables.Count >= MaxTables)
            {
                break;
            }
        }

        tables.Sort(static (x, y) => y.Bounds.Top.CompareTo(x.Bounds.Top) is var c and not 0 ? c : x.Bounds.Left.CompareTo(y.Bounds.Left));
        return new TableScan(tables, formBoxes);
    }

    /// <summary>Finds this frame's tables and adds them, in page space, to <paramref name="tables"/>.</summary>
    private void Run(List<PdfHtmlTable> tables)
    {
        var grids = new List<Grid>();

        // Tables a text source recognised come with their structure; their words are not looked at again.
        if (_frame.Turn == 0 && _a.Text.Origin == PdfHtmlTextOrigin.Recognized && _a.Text.Tables.Count > 0)
        {
            AddRecognised(grids);
        }

        if (_words.Count >= 6 && _words.Count <= MaxWords)
        {
            FindInWords(grids);
        }

        MergeBoxedHeaders(grids);

        foreach (Grid g in grids)
        {
            PdfHtmlTable? t = Finish(g);
            if (t is not null)
            {
                tables.Add(t);
                if (tables.Count >= MaxTables)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// A header drawn as a ruled box, with the body under it set without rules, is found as two grids. When the grid of words starts just under the box, in the
    /// same columns, the two are one table whose first rows are the box's.
    /// </summary>
    private static void MergeBoxedHeaders(List<Grid> grids)
    {
        for (int i = 0; i < grids.Count; i++)
        {
            Grid head = grids[i];
            if (!head.Ruled || head.Recognised || head.Rows > 4)
            {
                continue;
            }

            Grid? body = null;
            foreach (Grid g in grids)
            {
                if (g.Ruled || g.Recognised || g.Cols != head.Cols || g.T > head.B + 1 || g.T < head.B - 3 * Math.Max(12, (head.T - head.B) / head.Rows))
                {
                    continue;
                }

                // Every column of the body lies under the same column of the box.
                bool same = true;
                for (int c = 0; c < head.Cols && same; c++)
                {
                    double mid = (g.ColL[c] + g.ColR[c]) / 2;
                    same = mid >= head.ColL[c] - 2 && mid <= head.ColR[c] + 2;
                }

                if (same && (body is null || g.T > body.T))
                {
                    body = g;
                }
            }

            if (body is null)
            {
                continue;
            }

            int shift = head.Rows;
            foreach (GridCell c in body.Cells)
            {
                c.Row += shift;
                head.Cells.Add(c);
            }

            head.Rows += body.Rows;
            head.RowT = [.. head.RowT, .. body.RowT];
            head.RowB = [.. head.RowB, .. body.RowB];
            head.B = Math.Min(head.B, body.B);
            head.L = Math.Min(head.L, body.L);
            head.R = Math.Max(head.R, body.R);
            head.HeaderHint = shift;
            head.Ruled = false;
            grids.Remove(body);
            i = -1;
        }
    }

    // ---------------------------------------------------------------- words, rows, segments

    /// <summary>Finds ruled and unruled tables among the words that are left, adding their grids.</summary>
    private void FindInWords(List<Grid> grids)
    {
        List<TableRow> rows = BuildRows(_words);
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
            return;
        }

        AssignBold();
        EnsureRulings();

        FindRuled(grids);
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

        // Words of running heads and feet, and lines of running text (a paragraph beside a table, an article in columns), are not looked at for tables
        // that nothing draws: they would be joined to the table next to them, or make one of their own.
        List<TableWord> rest = [.. _words.Where(w => !used.Contains(w) && !w.Running && !w.Prose)];
        List<TableRow> rows2 = BuildRows(rest);
        foreach (TableRow r in rows2)
        {
            Split(r);
        }

        FindUnruled(rows2, grids);
    }

    /// <summary>Grids for the tables the text source recognised; the words of their cells are taken out of the words that are searched.</summary>
    private void AddRecognised(List<Grid> grids)
    {
        var byWord = new Dictionary<PdfHtmlTextWord, TableWord>(ReferenceEqualityComparer.Instance);
        foreach (TableWord w in _words)
        {
            byWord[w.Source] = w;
        }

        var taken = new HashSet<TableWord>();
        foreach (PdfHtmlTextTable t in _a.Text.Tables)
        {
            if (t.Rows > MaxRecognisedRows || t.Columns > MaxRecognisedColumns || t.Cells.Count == 0)
            {
                continue;
            }

            var g = new Grid
            {
                Rows = t.Rows,
                Cols = t.Columns,
                Ruled = false,
                Recognised = true,
                ColL = new double[t.Columns],
                ColR = new double[t.Columns],
                RowT = new double[t.Rows],
                RowB = new double[t.Rows],
            };
            Array.Fill(g.ColL, double.MaxValue);
            Array.Fill(g.ColR, double.MinValue);
            Array.Fill(g.RowT, double.MinValue);
            Array.Fill(g.RowB, double.MaxValue);
            bool ok = true;
            foreach (PdfHtmlTextTableCell c in t.Cells)
            {
                if (c.Row + c.RowSpan > t.Rows || c.Column + c.ColumnSpan > t.Columns)
                {
                    ok = false;
                    break;
                }

                var cell = new GridCell { Row = c.Row, Col = c.Column, RowSpan = c.RowSpan, ColSpan = c.ColumnSpan };
                foreach (PdfHtmlTextWord w in c.Words)
                {
                    if (byWord.TryGetValue(w, out TableWord? tw))
                    {
                        cell.Words.Add(tw);
                        taken.Add(tw);
                    }
                }

                g.Cells.Add(cell);
                if (c.ColumnSpan == 1)
                {
                    g.ColL[c.Column] = Math.Min(g.ColL[c.Column], c.Bounds.Left);
                    g.ColR[c.Column] = Math.Max(g.ColR[c.Column], c.Bounds.Right);
                }

                if (c.RowSpan == 1)
                {
                    g.RowT[c.Row] = Math.Max(g.RowT[c.Row], c.Bounds.Top);
                    g.RowB[c.Row] = Math.Min(g.RowB[c.Row], c.Bounds.Bottom);
                }
            }

            if (!ok || !RepairExtents(g, t.Bounds))
            {
                continue;
            }

            g.L = t.Bounds.Left;
            g.R = t.Bounds.Right;
            g.T = t.Bounds.Top;
            g.B = t.Bounds.Bottom;
            grids.Add(g);
        }

        if (taken.Count > 0)
        {
            _words.RemoveAll(taken.Contains);
        }
    }

    /// <summary>Fills columns and rows that no single cell fixes (all their cells span) by spreading the table's box evenly, and checks the extents run in order.</summary>
    private static bool RepairExtents(Grid g, PdfRectangle box)
    {
        for (int c = 0; c < g.Cols; c++)
        {
            if (g.ColL[c] > g.ColR[c])
            {
                g.ColL[c] = box.Left + (box.Right - box.Left) * c / g.Cols;
                g.ColR[c] = box.Left + (box.Right - box.Left) * (c + 1) / g.Cols;
            }
        }

        for (int r = 0; r < g.Rows; r++)
        {
            if (g.RowT[r] < g.RowB[r])
            {
                g.RowT[r] = box.Top - (box.Top - box.Bottom) * r / g.Rows;
                g.RowB[r] = box.Top - (box.Top - box.Bottom) * (r + 1) / g.Rows;
            }
        }

        return double.IsFinite(box.Left + box.Right + box.Top + box.Bottom);
    }

    private void Collect()
    {
        int seq = 0;
        int lineId = 0;
        foreach (PdfHtmlTextBlock block in _a.Text.Blocks)
        {
            bool running = block.Role is PdfTextRole.Header or PdfTextRole.Footer;
            bool prose = IsProse(block, _frame);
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
                    if ((w.Turn & 3) != _frame.Turn)
                    {
                        continue;
                    }

                    PdfRectangle b = _frame.Map(w.Bounds);
                    if (!w.IsVisible || w.Text.Length == 0 || !double.IsFinite(b.Left + b.Right + b.Top + b.Bottom) || b.Right < b.Left || b.Top < b.Bottom)
                    {
                        continue;
                    }

                    if (_words.Count > MaxWords)
                    {
                        return;
                    }

                    _words.Add(new TableWord(w, b, seq++, lineId, rtl, false, running) { Prose = prose });
                }
            }
        }
    }

    /// <summary>
    /// True for a block of running text: at least <see cref="ProseLines"/> lines of at least <see cref="ProseWords"/> words each (the median), most of them as
    /// wide as the widest. A table's cells come out as short lines or few lines.
    /// </summary>
    private static bool IsProse(PdfHtmlTextBlock block, TableFrame frame)
    {
        if (block.Lines.Count < ProseLines)
        {
            return false;
        }

        var counts = new List<double>(block.Lines.Count);
        double widest = 0;
        int solid = 0;
        foreach (PdfHtmlTextLine line in block.Lines)
        {
            counts.Add(line.Words.Count);
            PdfRectangle lb = frame.Map(line.Bounds);
            widest = Math.Max(widest, lb.Right - lb.Left);

            // A line of text has no gap in it wide enough to separate cells.
            bool whole = true;
            for (int i = 1; i < line.Words.Count && whole; i++)
            {
                PdfRectangle a = frame.Map(line.Words[i - 1].Bounds);
                PdfRectangle b = frame.Map(line.Words[i].Bounds);
                double gap = Math.Max(b.Left - a.Right, a.Left - b.Right);
                whole = gap <= CellGapEm * Math.Max(line.Words[i - 1].FontSize, line.Words[i].FontSize);
            }

            if (whole)
            {
                solid++;
            }
        }

        if (solid < 0.8 * block.Lines.Count)
        {
            return false;
        }

        if (Median(counts) < ProseWords || widest <= 0)
        {
            return false;
        }

        int full = 0;
        foreach (PdfHtmlTextLine line in block.Lines)
        {
            PdfRectangle fb = frame.Map(line.Bounds);
            if (fb.Right - fb.Left >= 0.85 * widest)
            {
                full++;
            }
        }

        return full >= 0.6 * block.Lines.Count;
    }

    /// <summary>Marks the words set in a bold face, which text recognised from a picture never is.</summary>
    private void AssignBold()
    {
        foreach (TableWord w in _words)
        {
            w.Bold = w.Source.IsBold;
        }
    }

    private void EnsureRulings()
    {
        if (_rulings is not null)
        {
            return;
        }

        TableRulings? page = _pageRulings.Value;
        if (page is null)
        {
            page = new TableRulings(_a.Height);
            _pageRulings.Value = page;
            try
            {
                _a.DisplayList.Replay(page, null);
            }
            catch (Exception e) when (e is PdfFormatException or PdfLimitException)
            {
                // A page that cannot be interpreted again still has its words; tables are then found from them alone.
                _a.DiagnosticList.Add(new PdfHtmlDiagnostic(PdfSeverity.Warning, PdfHtmlDiagnosticSource.Converter, _a.PageIndex, "table-rules-unavailable", "the page's drawing could not be read, so tables are found from the text alone"));
            }
        }

        _rulings = _frame.Turn == 0 ? page : page.Turned(_frame);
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
        bool curEa = false;
        foreach (TableWord w in sorted)
        {
            if (cur is not null)
            {
                double overlap = Math.Min(cur.Top, w.T) - Math.Max(cur.Bottom, w.B);
                double smaller = Math.Min(cur.Top - cur.Bottom, w.Height);
                // East Asian text beside Latin words or digits of the same size: the boxes are cut from different font metrics, so their extents are offset by
                // a few tenths of an em while their centres stay together; that is still one line.
                if (overlap >= 0.85 * smaller || overlap >= 0.6 * smaller && Math.Abs(cur.Cy - w.Cy) <= 0.3 * Math.Min(cur.Size, w.Size) && Math.Abs(cur.Size - w.Size) <= 0.03 * cur.Size && (curEa || IsEastAsian(w.Text)))
                {
                    cur.Words.Add(w);
                    curEa |= IsEastAsian(w.Text);
                    cur.Bottom = Math.Min(cur.Bottom, w.B);
                    cur.Top = Math.Max(cur.Top, w.T);
                    continue;
                }
            }

            cur = new TableRow(w.Cy, w.Size) { Bottom = w.B, Top = w.T };
            curEa = IsEastAsian(w.Text);
            cur.Words.Add(w);
            rows.Add(cur);
        }

        AttachMarks(rows);
        rows.RemoveAll(static r => r.Words.Count == 0);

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

    /// <summary>True when the text holds an ideograph, kana, Hangul or full-width character.</summary>
    private static bool IsEastAsian(string text)
    {
        foreach (char c in text)
        {
            if (c is >= '\u1100' and <= '\u11FF' or >= '\u2E80' and <= '\uD7AF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFFEF')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A footnote mark or an exponent is set smaller and raised or lowered, so it falls outside the baseline of its word's line and would make a row of its
    /// own. A short mark of smaller type that touches a word of the row above or below, within a line's height, joins that row.
    /// </summary>
    private static void AttachMarks(List<TableRow> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            TableRow r = rows[i];
            if (r.Words.Count == 0 || r.Words.Count > 2 || r.Words.Any(static w => w.Text.Length > 3))
            {
                continue;
            }

            foreach (int j in new[] { i - 1, i + 1 })
            {
                if (j < 0 || j >= rows.Count || rows[j].Words.Count == 0)
                {
                    continue;
                }

                TableRow host = rows[j];
                bool all = true;
                foreach (TableWord w in r.Words)
                {
                    bool attached = false;
                    foreach (TableWord h in host.Words)
                    {
                        // Smaller type, the mark's centre within the host word's line, and touching its end (or its start).
                        double reach = 0.35 * h.Size;
                        bool touches = (w.L >= h.R - 1 && w.L - h.R <= reach) || (h.L >= w.R - 1 && h.L - w.R <= reach);
                        if (w.Size <= 0.85 * h.Size && touches && Math.Abs(w.Cy - h.Cy) <= 0.9 * h.Size)
                        {
                            attached = true;
                            break;
                        }
                    }

                    if (!attached)
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                {
                    foreach (TableWord w in r.Words)
                    {
                        host.Words.Add(w);
                        host.Top = Math.Max(host.Top, w.T);
                        host.Bottom = Math.Min(host.Bottom, w.B);
                    }

                    r.Words.Clear();
                    break;
                }
            }
        }
    }

    /// <summary>Cuts a row into cell candidates at gaps wider than <see cref="CellGapEm"/> font sizes.</summary>
    internal static void Split(TableRow row)
    {
        row.Segs = [];
        TableSeg? seg = null;
        double maxR = double.MinValue;
        double prevSize = 0;
        string prevText = "";
        foreach (TableWord w in row.Words)
        {
            double gap = w.L - maxR;
            double size = Math.Max(prevSize, w.Size);
            bool cut = gap > CellGapEm * size && gap > 2;

            // Dense tables set numbers closer than a cell gap. Two numbers a space apart are two cells, unless the second goes on the first as a group of
            // thousands ("7 267,9").
            if (!cut && gap > NumberGapEm * size && gap > 1.2 && IsNumeric(prevText) && IsNumeric(w.Text) && !ThousandsContinue(prevText, w.Text))
            {
                cut = true;
            }

            if (seg is null || (cut && !w.Source.NoSpaceBefore))
            {
                seg = new TableSeg();
                row.Segs.Add(seg);
            }

            seg.Add(w);
            maxR = Math.Max(maxR, w.R);
            prevSize = w.Size;
            prevText = w.Text;
        }
    }

    /// <summary>True when <paramref name="next"/> reads as a further group of three digits of the number that <paramref name="prev"/> begins or continues.</summary>
    private static bool ThousandsContinue(string prev, string next)
    {
        int i = 0;
        while (i < next.Length && char.IsDigit(next[i]))
        {
            i++;
        }

        if (i != 3 || (i < next.Length && next[i] is not ('.' or ',')))
        {
            return false;
        }

        int j = prev.Length;
        while (j > 0 && char.IsDigit(prev[j - 1]))
        {
            j--;
        }

        int run = prev.Length - j;
        return run is >= 1 and <= 3 && (j == 0 || prev[j - 1] is not ('.' or ','));
    }

    // ---------------------------------------------------------------- the last step: header, refusals, the public table

    private PdfHtmlTable? Finish(Grid g)
    {
        TrimEmptyEdges(g);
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
        int headerRows = Math.Max(g.HeaderHint, DetectHeaderRows(g, at, texts, ordered));
        List<int> headerCols = DetectHeaderColumns(g, headerRows);

        bool accepted = Accept(g, at, texts, ordered, headerRows);
        if (!accepted)
        {
            return null;
        }

        // Header rows may need spans the finder could not see in unruled text.
        if (!g.Ruled && !g.Recognised && headerRows > 0)
        {
            SplitHeaderSegments(g, at, headerRows, texts, ordered);
            InferHeaderSpans(g, at, headerRows, rtl);
        }

        if (!g.Ruled && !g.Recognised)
        {
            InferBodyRowSpans(g, at, headerRows);
        }

        return Build(g, headerRows, headerCols, rtl, texts, ordered);
    }

    /// <summary>
    /// Drops rows and columns at the edge of a grid that hold no words in any cell that starts in them (a ruled box around a caption, an empty margin column
    /// between two rules), moving the other cells up or left.
    /// </summary>
    private static void TrimEmptyEdges(Grid g)
    {
        bool changed = true;
        while (changed && g.Rows > 1 && g.Cols > 1)
        {
            changed = false;
            if (g.Cells.All(c => c.Row != 0 || c.Words.Count == 0) && g.Cells.All(c => c.Row != 0 || c.RowSpan == 1))
            {
                RemoveRow(g, 0);
                changed = true;
            }
            else if (g.Cells.All(c => c.Row + c.RowSpan - 1 != g.Rows - 1 || c.Words.Count == 0) && g.Cells.All(c => c.Row + c.RowSpan - 1 != g.Rows - 1 || c.Row == g.Rows - 1))
            {
                RemoveRow(g, g.Rows - 1);
                changed = true;
            }
            else if (g.Cells.All(c => c.Col != 0 || c.Words.Count == 0) && g.Cells.All(c => c.Col != 0 || c.ColSpan == 1))
            {
                RemoveColumn(g, 0);
                changed = true;
            }
            else if (g.Cells.All(c => c.Col + c.ColSpan - 1 != g.Cols - 1 || c.Words.Count == 0) && g.Cells.All(c => c.Col + c.ColSpan - 1 != g.Cols - 1 || c.Col == g.Cols - 1))
            {
                RemoveColumn(g, g.Cols - 1);
                changed = true;
            }
        }
    }

    private static void RemoveRow(Grid g, int row)
    {
        g.Cells.RemoveAll(c => c.Row == row);
        foreach (GridCell c in g.Cells)
        {
            if (c.Row > row)
            {
                c.Row--;
            }
        }

        g.RowT = [.. g.RowT.Where((_, i) => i != row)];
        g.RowB = [.. g.RowB.Where((_, i) => i != row)];
        g.Rows--;
        if (g.Rows > 0)
        {
            g.T = g.RowT[0];
            g.B = g.RowB[^1];
        }
    }

    private static void RemoveColumn(Grid g, int col)
    {
        g.Cells.RemoveAll(c => c.Col == col);
        foreach (GridCell c in g.Cells)
        {
            if (c.Col > col)
            {
                c.Col--;
            }
        }

        g.ColL = [.. g.ColL.Where((_, i) => i != col)];
        g.ColR = [.. g.ColR.Where((_, i) => i != col)];
        g.Cols--;
        if (g.Cols > 0)
        {
            g.L = g.ColL[0];
            g.R = g.ColR[^1];
        }
    }

    private PdfHtmlTable Build(Grid g, int headerRows, List<int> headerCols, bool rtl, Dictionary<GridCell, string> texts, Dictionary<GridCell, List<TableWord>> ordered)
    {
        // Cells are re-read after span inference: spans changed, and empty positions are filled with empty cells.
        var occupied = new bool[g.Rows, g.Cols];
        var cells = new List<PdfHtmlTableCell>(g.Rows * g.Cols);
        var primary = new GridCell?[g.Rows, g.Cols];
        foreach (GridCell c in g.Cells.OrderBy(static c => c.Row).ThenBy(static c => c.Col))
        {
            if (c.Row < 0 || c.Row >= g.Rows || c.Col < 0 || c.Col >= g.Cols)
            {
                continue;
            }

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
                bool header = c.Row < headerRows || (c.Row >= headerRows && headerCols.Contains(c.Col));
                List<TableWord> words = ordered.TryGetValue(c, out List<TableWord>? ow) ? ow : [];
                string text = texts.TryGetValue(c, out string? tx) ? tx : string.Empty;
                double l = g.ColL[c.Col];
                double rr = g.ColR[c.Col + cs - 1];
                double t = g.RowT[c.Row];
                double b = g.RowB[c.Row + rs - 1];
                int col = rtl ? g.Cols - c.Col - cs : c.Col;
                cells.Add(new PdfHtmlTableCell(c.Row, col, rs, cs, _frame.Unmap(new PdfRectangle(Math.Min(l, rr), Math.Min(t, b), Math.Max(l, rr), Math.Max(t, b))), header, text, [.. words.Select(static w => w.Source)]));
            }
        }

        var cols = new (double, double)[g.Cols];
        for (int k = 0; k < g.Cols; k++)
        {
            cols[rtl ? g.Cols - 1 - k : k] = (g.ColL[k], g.ColR[k]);
        }

        if (_asideLines is null)
        {
            FindAsideLines();
        }

        (bool top, bool bottom) = PageEdges(g);
        return new PdfHtmlTable(_frame.Unmap(new PdfRectangle(g.L, g.B, g.R, g.T)), g.Rows, g.Cols, cells, headerRows, headerCols.Count > 0 && headerCols[0] == 0 ? 1 : 0, g.Ruled, rtl, cols, top, bottom, _frame.Turn);
    }

    /// <summary>
    /// The lines of the page that are notes of a table rather than body text: a line starting a note, a source or a table or figure caption, or a footnote
    /// number or symbol (false: stands below the table), and a label that says a table goes on (true: stands above it).
    /// </summary>
    private Dictionary<int, bool>? _asideLines;

    private void FindAsideLines()
    {
        var first = new Dictionary<int, TableWord>();
        var text = new Dictionary<int, System.Text.StringBuilder>();
        foreach (TableWord w in _words.OrderBy(static w => w.Seq))
        {
            if (!first.ContainsKey(w.LineId))
            {
                first[w.LineId] = w;
                text[w.LineId] = new System.Text.StringBuilder();
            }

            if (text[w.LineId].Length < 120)
            {
                text[w.LineId].Append(w.Text).Append(' ');
            }
        }

        _asideLines = [];
        foreach ((int id, TableWord f) in first)
        {
            string t = text[id].ToString().Trim();
            string head = f.Text.Trim('(', '[');
            if (t.Contains("continued", StringComparison.OrdinalIgnoreCase) && t.Length <= 80 && (t.StartsWith("table", StringComparison.OrdinalIgnoreCase) || t.StartsWith('(')))
            {
                _asideLines[id] = true;
            }
            else if (head.StartsWith("note", StringComparison.OrdinalIgnoreCase) && head.Trim(':', 's', 'S').Length <= 4 && t.Length > head.Length
                || head.StartsWith("source", StringComparison.OrdinalIgnoreCase) && head.EndsWith(':')
                || head.Length is >= 1 and <= 3 && head.All(static c => c is '*' or '†' or '‡' or '§' or '¶' or '#') && t.Length > head.Length)
            {
                _asideLines[id] = false;
            }
        }

        // The lines a note goes on over, set at its own leading, are part of it.
        List<TableWord> order = [.. first.Values.OrderByDescending(static w => w.Cy)];
        for (int i = 1; i < order.Count; i++)
        {
            TableWord prev = order[i - 1];
            TableWord cur = order[i];
            if (!_asideLines.ContainsKey(cur.LineId) && _asideLines.TryGetValue(prev.LineId, out bool above) && !above && prev.Cy - cur.Cy <= 1.8 * prev.Size && Math.Abs(cur.Size - prev.Size) <= 0.05 * prev.Size)
            {
                _asideLines[cur.LineId] = false;
            }
        }
    }

    /// <summary>Whether nothing but running heads stands above the table and nothing but running feet below it (the outer sixth of the page counts as head and foot).</summary>
    private (bool Top, bool Bottom) PageEdges(Grid g)
    {
        bool top = true;
        bool bottom = true;
        double headZone = _pageH * 0.85;
        double footZone = _pageH * 0.15;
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

            // A note, a source line or a caption under the table, or a "continued" label over it, is not more of the page's body: the table goes on past it.
            if (_asideLines is not null && _asideLines.TryGetValue(w.LineId, out bool above) && above == w.Cy > g.T)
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
        // Numbers have no direction of their own, so they do not vote; a table of one Arabic column and four numeric ones is still right to left.
        int rtl = 0;
        int all = 0;
        foreach (GridCell c in g.Cells)
        {
            foreach (TableWord w in c.Words)
            {
                if (IsNumeric(w.Text))
                {
                    continue;
                }

                all++;
                if (w.Rtl || HasRightToLeftLetter(w.Text))
                {
                    rtl++;
                }
            }
        }

        return all > 0 && rtl * 2 > all;
    }

    private static bool HasRightToLeftLetter(string text)
    {
        foreach (char ch in text)
        {
            if (ch is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF')
            {
                return true;
            }
        }

        return false;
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

        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            // A piece cut from the word before it by a change of type sticks to it, unless a real gap stands between them (a space in the text).
            if (i > 0 && (!words[i].Source.NoSpaceBefore || Math.Max(words[i].L - words[i - 1].R, words[i - 1].L - words[i].R) > 0.18 * words[i].Size))
            {
                sb.Append(' ');
            }

            sb.Append(words[i].Text);
        }

        return sb.ToString();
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
