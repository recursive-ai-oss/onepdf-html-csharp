namespace OnePdf.Html;

internal sealed partial class TableDetector
{
    // ---------------------------------------------------------------- tables of aligned words

    /// <summary>
    /// Tables without a drawn grid. Rows with at least two cell-sized segments that follow one another make a run; the run's columns are the gaps that stay
    /// open down the rows (a few rows may cross them: a title over two columns, a note across the table); rows of one cell that fall inside the run's
    /// width belong to it as wrapped lines or spanning cells, rows outside it (text beside the table) do not.
    /// </summary>
    private void FindUnruled(List<TableRow> rows, List<Grid> grids)
    {
        int n = rows.Count;
        int i = 0;
        int claimed = -1;
        while (i < n)
        {
            if (rows[i].Segs.Count < 2)
            {
                i++;
                continue;
            }

            var idx = new List<int> { i };
            var gaps = new List<double>();
            int last = i;
            for (int j = i + 1; j < n; j++)
            {
                double gap = rows[last].Cy - rows[j].Cy;
                double fs = rows[last].Size;
                double limit = gaps.Count >= 2 ? Math.Max(4.0 * fs, 3.4 * Median([.. gaps])) : 4.0 * fs;
                // A cell that wraps puts one or two single-segment rows between two rows of the table; the pitch is then measured from the row just above.
                double near = j - 1 > last && j - 1 - last <= MaxWrappedLines && WrapsFrom(rows, last, j - 1) ? rows[j - 1].Cy - rows[j].Cy : gap;
                if (Math.Min(gap, near) > limit)
                {
                    break;
                }

                if (rows[j].Segs.Count >= 2)
                {
                    gaps.Add(gap);
                    idx.Add(j);
                    last = j;
                }
            }

            // A numbered heading right over the table ("7.1   Results": the number, a gap, the title) has two cell-sized pieces like a row of two cells,
            // but the rows under it have more; it is the table's title, not its first row.
            while (idx.Count >= 3 && IsNumberedHeading(rows[idx[0]]) && rows[idx[1]].Segs.Count >= 3)
            {
                idx.RemoveAt(0);
            }

            // The last row's cell may wrap: single-segment lines set at the type's own leading, tighter than the table's rows, still belong to it.
            int end = last;
            if (idx.Count >= 2)
            {
                double pitch = Median([.. gaps]);
                while (end + 1 < n && end - last < MaxWrappedLines && rows[end + 1].Segs.Count == 1)
                {
                    double step = rows[end].Cy - rows[end + 1].Cy;
                    if (step > 1.45 * rows[end].Size || step >= 0.93 * pitch)
                    {
                        break;
                    }

                    end++;
                }

                // A header cell that wraps and is set against the bottom of its row puts its first line above the row, alone on its baseline.
                int first = idx[0];
                if (first - 1 > claimed && IsWrappedHeaderLine(rows[first - 1], rows[first]))
                {
                    first--;
                }

                Grid? g = GridFromRun(rows, first, end, idx);
                if (g is not null)
                {
                    claimed = end;
                    grids.Add(g);
                }
            }

            i = end + 1;
        }
    }

    /// <summary>
    /// Which of the first rows are upper lines of wrapped header cells: rows before the first full row, one leading apart, each a few cells, and every cell
    /// of each stands over exactly one cell of the row below (a header that spans several columns stands over several and is a header of its own).
    /// </summary>
    private static bool[] WrappedHeaderLines(List<TableRow> rows, List<List<(int Col, int Span, TableSeg Seg)>> placed, int maxCols)
    {
        var result = new bool[rows.Count];
        int full = 0;
        while (full < rows.Count && placed[full].Count * 2 <= maxCols)
        {
            full++;
        }

        // Nothing above the first full row, or the table starts with a run of sparse rows that are not lines of one cell each (a title, a note).
        if (full == 0 || full >= rows.Count || full > MaxWrappedLines)
        {
            return result;
        }

        for (int k = 0; k < full; k++)
        {
            double step = rows[k].Cy - rows[k + 1].Cy;
            if (step <= 0 || step > 1.45 * rows[k].Size || step < 0.7 * rows[k].Size)
            {
                return new bool[rows.Count];
            }

            foreach ((int _, int _, TableSeg s) in placed[k])
            {
                int over = 0;
                foreach ((int _, int _, TableSeg c) in placed[k + 1])
                {
                    double overlap = Math.Min(s.R, c.R) - Math.Max(s.L, c.L);
                    if (overlap >= 0.5 * Math.Min(s.R - s.L, c.R - c.L))
                    {
                        over++;
                    }
                }

                if (over != 1 || s.R - s.L > 4 * (placed[k + 1].Max(static p => p.Seg.R - p.Seg.L)) + 4)
                {
                    return new bool[rows.Count];
                }
            }

            result[k] = true;
        }

        return result;
    }

    /// <summary>True when <paramref name="line"/> is one single word right above <paramref name="row"/>, standing over that cell (the two overlap by at least half of the narrower): the first line of a wrapped header cell.</summary>
    private static bool IsWrappedHeaderLine(TableRow line, TableRow row)
    {
        if (line.Segs.Count != 1 || line.Segs[0].Words.Count > 1 || line.Cy - row.Cy <= 0)
        {
            return false;
        }

        double step = line.Cy - row.Cy;
        if (step > 1.45 * row.Size || step < 0.7 * row.Size)
        {
            return false;
        }

        TableSeg s = line.Segs[0];
        foreach (TableSeg c in row.Segs)
        {
            double overlap = Math.Min(s.R, c.R) - Math.Max(s.L, c.L);
            if (overlap >= 0.5 * Math.Min(s.R - s.L, c.R - c.L) && s.R - s.L <= 4 * (c.R - c.L) + 4)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True for a row of exactly two pieces, the first a section number (digits and one or more dots, with at least one dot: "7.1", "2.3.4").</summary>
    private static bool IsNumberedHeading(TableRow row)
    {
        if (row.Segs.Count != 2 || row.Segs[0].Words.Count != 1)
        {
            return false;
        }

        string t = row.Segs[0].Words[0].Text.TrimEnd('.');
        bool dot = false;
        foreach (char c in t)
        {
            if (c == '.')
            {
                dot = true;
            }
            else if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return dot && t.Length >= 3 && t[0] != '.' && t[^1] != '.' && row.Segs[1].Words.Count >= 2;
    }

    /// <summary>Most single-segment lines one wrapped cell may put between two rows of a table.</summary>
    private const int MaxWrappedLines = 6;

    /// <summary>True when the rows after <paramref name="last"/> up to <paramref name="to"/> are single lines of one wrapped cell: each set at the type's own leading below the one before.</summary>
    private static bool WrapsFrom(List<TableRow> rows, int last, int to)
    {
        // A line of a wrapped cell is no wider than the cells of the row it belongs to.
        double widest = rows[last].Segs.Max(static sg => sg.Width);
        for (int k = last + 1; k <= to; k++)
        {
            if (rows[k].Segs.Count != 1 || rows[k].Segs[0].Width > 1.5 * widest || rows[k - 1].Cy - rows[k].Cy > 1.7 * rows[k].Size)
            {
                // The first line may sit lower, set against the middle of a tall cell.
                if (k == last + 1 && rows[k].Segs.Count == 1)
                {
                    continue;
                }

                return false;
            }
        }

        return true;
    }

    private Grid? GridFromRun(List<TableRow> all, int firstRow, int lastRow, List<int> multi)
    {
        // Segments that recur in other rows of the run mark where the table's columns are; the rest (a paragraph beside the table, a stray note) is not table.
        var segs = new List<TableSeg>();
        foreach (int k in multi)
        {
            segs.AddRange(all[k].Segs);
        }

        double[] ls = [.. segs.Select(static s => s.L).OrderBy(static v => v)];
        double[] rs = [.. segs.Select(static s => s.R).OrderBy(static v => v)];
        int need = Math.Min(2, multi.Count - 1) + 1;
        double xmin = double.MaxValue;
        double xmax = double.MinValue;
        var recurring = new HashSet<TableSeg>();
        foreach (TableSeg s in segs)
        {
            int best = Math.Max(Count(ls, rs, s.L + 1), Math.Max(Count(ls, rs, s.R - 1), Count(ls, rs, (s.L + s.R) / 2)));
            if (best >= need)
            {
                recurring.Add(s);
                xmin = Math.Min(xmin, s.L);
                xmax = Math.Max(xmax, s.R);
            }
        }

        if (recurring.Count < 4 || xmax <= xmin)
        {
            return null;
        }

        var runRows = new List<TableRow>();
        for (int k = firstRow; k <= lastRow; k++)
        {
            TableRow r = all[k];
            if (r.Segs.Count >= 2)
            {
                // Cells that stand outside the recurring ones are dropped: they belong to something beside the table.
                var keep = r.Segs.Where(s => s.R > xmin - 1 && s.L < xmax + 1).ToList();
                if (keep.Count == 0)
                {
                    continue;
                }

                runRows.Add(new TableRow(r.Cy, r.Size) { Bottom = r.Bottom, Top = r.Top, Segs = keep });
            }
            else if (r.Segs.Count == 1 && r.Segs[0].R > xmin && r.Segs[0].L < xmax && !(r.Segs[0].L < xmin - 2 && r.Segs[0].R > xmax + 2 && r.Segs[0].Words.Count >= 7))
            {
                // A wrapped line or a cell across columns. A long line that sticks out past both sides of the table is a paragraph, not a cell.
                runRows.Add(new TableRow(r.Cy, r.Size) { Bottom = r.Bottom, Top = r.Top, Segs = [r.Segs[0]] });
            }
        }

        if (runRows.Count < 2)
        {
            return null;
        }

        // Columns: the stretches of the width where at most a few rows have text, between the stretches where rows do.
        var sizes = runRows.Select(static r => r.Size).ToList();
        double minGutter = Math.Max(3, 0.6 * Median(sizes));
        int allowed = Math.Max(1, runRows.Count / 4);
        List<(double L, double R)> gutters = Gutters(runRows, allowed, minGutter);
        int cols = gutters.Count + 1;
        if (cols < 2)
        {
            return null;
        }

        double[] colL = new double[cols];
        double[] colR = new double[cols];
        double gl = runRows.Min(static r => r.Segs.Min(static s => s.L));
        double gr = runRows.Max(static r => r.Segs.Max(static s => s.R));
        for (int c = 0; c < cols; c++)
        {
            colL[c] = c == 0 ? gl : gutters[c - 1].R;
            colR[c] = c == cols - 1 ? gr : gutters[c].L;
        }

        // Each segment covers the columns it overlaps; a segment between two columns spans both.
        var placed = new List<List<(int Col, int Span, TableSeg Seg)>>(runRows.Count);
        foreach (TableRow r in runRows)
        {
            var list = new List<(int, int, TableSeg)>();
            foreach (TableSeg s in r.Segs)
            {
                int c1 = -1;
                int c2 = -1;
                for (int c = 0; c < cols; c++)
                {
                    if (s.R > colL[c] + 1.5 && s.L < colR[c] - 1.5)
                    {
                        if (c1 < 0)
                        {
                            c1 = c;
                        }

                        c2 = c;
                    }
                }

                if (c1 < 0)
                {
                    // Inside a gutter: it sits over the two columns on either side.
                    int gi = 0;
                    for (int k = 0; k < gutters.Count; k++)
                    {
                        if ((s.L + s.R) / 2 >= gutters[k].L)
                        {
                            gi = k;
                        }
                    }

                    // Text that lies in a gap between columns starts a spanning cell: it sits at the cell's left edge, which is left of the numbers beneath
                    // it. Only text centred between the two columns, about equally far from both, spans them.
                    double toPrev = Math.Max(0.01, s.L - colR[gi]);
                    double toNext = Math.Max(0.01, colL[Math.Min(cols - 1, gi + 1)] - s.R);
                    if (Math.Min(toPrev, toNext) >= 0.85 * Math.Max(toPrev, toNext))
                    {
                        c1 = gi;
                        c2 = Math.Min(cols - 1, gi + 1);
                    }
                    else
                    {
                        c1 = c2 = Math.Min(cols - 1, gi + 1);
                    }
                }

                // Two segments may land in one column when the gutter between them was crossed too often; they are then one cell.
                if (list.Count > 0 && list[^1].Item1 == c1)
                {
                    var (pc, ps, pseg) = list[^1];
                    var merged = new TableSeg();
                    foreach (TableWord w in pseg.Words)
                    {
                        merged.Add(w);
                    }

                    foreach (TableWord w in s.Words)
                    {
                        merged.Add(w);
                    }

                    list[^1] = (pc, Math.Max(ps, c2 - c1 + 1), merged);
                }
                else
                {
                    list.Add((c1, c2 - c1 + 1, s));
                }
            }

            placed.Add(list);
        }

        // Rows of the table: baselines joined when they are lines of one wrapped cell, and cut where a rule or a shaded band changes.
        List<double> boundaries = Boundaries(gl, gr, runRows[0].Top, runRows[^1].Bottom);
        var gapList = new List<double>();
        for (int k = 0; k + 1 < runRows.Count; k++)
        {
            gapList.Add(runRows[k].Cy - runRows[k + 1].Cy);
        }

        double reference = Percentile(gapList, 0.75);
        int maxCols = placed.Max(static p => p.Count);
        bool[] wrappedAbove = WrappedHeaderLines(runRows, placed, maxCols);
        var groups = new List<List<int>>();
        var groupCols = new List<HashSet<int>>();
        int lead = -2;
        int leadNext = -2;
        for (int k = 0; k < runRows.Count; k++)
        {
            bool join = false;
            lead = leadNext;
            leadNext = -2;
            if (k > 0 && groups.Count > 0)
            {
                double gap = runRows[k - 1].Cy - runRows[k].Cy;
                bool hard = boundaries.Any(b => b < runRows[k - 1].Cy && b > runRows[k].Cy);
                bool sparse = placed[k].Count < maxCols;
                bool subset = placed[k].All(p => groupCols[^1].Contains(p.Col));
                // A wrapped line sits at the type's own leading, closer than the rows do; with little padding the two differ by less than a third.
                join = !hard && sparse && subset && (gap <= 0.72 * reference || (gap <= 1.6 * runRows[k].Size && gap < 0.93 * reference));

            }

            // The line of a tall cell that is set against the middle of its row sits above the row's baseline: it belongs to the fuller row just below it
            // when that is much nearer than the row above.
            if (k > 0 && placed[k].Count == 1 && k + 1 < runRows.Count && placed[k + 1].Count * 2 > maxCols
                && runRows[k].Cy - runRows[k + 1].Cy < 0.5 * (runRows[k - 1].Cy - runRows[k].Cy) && runRows[k].Cy - runRows[k + 1].Cy < 0.6 * runRows[k].Size
                && k + 2 < runRows.Count && placed[k + 2].Count == 1 && placed[k + 2][0].Col == placed[k][0].Col && runRows[k + 1].Cy - runRows[k + 2].Cy <= 1.7 * runRows[k].Size)
            {
                join = false;
                leadNext = k;
            }

            // The first line of a header cell that wraps stands alone above the header row, which takes it in.
            if (k == 0 && placed[0].Count == 1 && runRows.Count > 1 && placed[1].Count * 2 > maxCols && runRows[0].Cy - runRows[1].Cy <= 1.45 * runRows[0].Size)
            {
                leadNext = 0;
            }

            // The fuller row just below such a line takes it in.
            if (k > 0 && groups.Count > 0 && lead == k - 1 && placed[k].Count * 2 > maxCols)
            {
                join = true;
            }

            // Header cells that wrap to several lines, set against the bottom of the header row, leave their upper lines on baselines of their own, a few
            // cells to a baseline: each such line belongs to the row below it.
            if (k > 0 && groups.Count > 0 && wrappedAbove[k - 1])
            {
                join = true;
            }

            if (join)
            {
                groups[^1].Add(k);
                foreach ((int col, _, _) in placed[k])
                {
                    groupCols[^1].Add(col);
                }
            }
            else
            {
                groups.Add([k]);
                groupCols.Add([.. placed[k].Select(static p => p.Col)]);
            }
        }

        int rowsN = groups.Count;
        var g = new Grid { Rows = rowsN, Cols = cols, Ruled = false, ColL = new double[cols], ColR = new double[cols], RowT = new double[rowsN], RowB = new double[rowsN] };
        for (int c = 0; c < cols; c++)
        {
            // Column extents are those of the text in it (single-column cells only), which a table on the next page shares.
            double l = double.MaxValue;
            double r = double.MinValue;
            foreach (List<(int Col, int Span, TableSeg Seg)> row in placed)
            {
                foreach ((int col, int span, TableSeg seg) in row)
                {
                    if (col == c && span == 1)
                    {
                        l = Math.Min(l, seg.L);
                        r = Math.Max(r, seg.R);
                    }
                }
            }

            g.ColL[c] = l <= r ? l : colL[c];
            g.ColR[c] = l <= r ? r : colR[c];
        }

        double top = double.MinValue;
        double bottom = double.MaxValue;
        for (int gi = 0; gi < rowsN; gi++)
        {
            var cellsByCol = new Dictionary<int, GridCell>();
            double t = double.MinValue;
            double b = double.MaxValue;
            foreach (int k in groups[gi])
            {
                t = Math.Max(t, runRows[k].Top);
                b = Math.Min(b, runRows[k].Bottom);
                foreach ((int col, int span, TableSeg seg) in placed[k])
                {
                    if (!cellsByCol.TryGetValue(col, out GridCell? cell))
                    {
                        cell = new GridCell { Row = gi, Col = col, ColSpan = span };
                        cellsByCol[col] = cell;
                        g.Cells.Add(cell);
                    }

                    cell.ColSpan = Math.Max(cell.ColSpan, span);
                    cell.Words.AddRange(seg.Words);
                }
            }

            g.RowT[gi] = t;
            g.RowB[gi] = b;
            top = Math.Max(top, t);
            bottom = Math.Min(bottom, b);
        }

        // A cell may not run into another one's place when two spanning cells met in a group.
        FixOverlaps(g);
        g.L = g.ColL.Min();
        g.R = g.ColR.Max();
        g.T = top;
        g.B = bottom;
        return g;
    }

    /// <summary>When spans of cells of one row overlap (a cell merged from two lines), the later cell is cut back to start where the earlier ends.</summary>
    private static void FixOverlaps(Grid g)
    {
        var gone = new List<GridCell>();
        foreach (var row in g.Cells.GroupBy(static c => c.Row))
        {
            int edge = 0;
            GridCell? previous = null;
            foreach (GridCell c in row.OrderBy(static c => c.Col))
            {
                if (c.Col < edge)
                {
                    if (edge >= g.Cols && previous is not null)
                    {
                        // Nothing is left to the right of the cell before: the two are one cell.
                        previous.Words.AddRange(c.Words);
                        gone.Add(c);
                        continue;
                    }

                    int shift = edge - c.Col;
                    c.Col = edge;
                    c.ColSpan = Math.Max(1, c.ColSpan - shift);
                }

                edge = c.Col + c.ColSpan;
                previous = c;
            }
        }

        g.Cells.RemoveAll(gone.Contains);
    }

    /// <summary>Stretches wider than <paramref name="minWidth"/> that at most <paramref name="allowed"/> rows of the run have text across.</summary>
    private static List<(double L, double R)> Gutters(List<TableRow> rows, int allowed, double minWidth)
    {
        var events = new List<(double X, int D)>();
        foreach (TableRow r in rows)
        {
            foreach (TableSeg s in r.Segs)
            {
                events.Add((s.L, 1));
                events.Add((s.R, -1));
            }
        }

        events.Sort(static (a, b) =>
        {
            int c = a.X.CompareTo(b.X);
            return c != 0 ? c : b.D.CompareTo(a.D);
        });

        var result = new List<(double, double)>();
        int depth = 0;
        double start = 0;
        bool open = false;
        for (int i = 0; i < events.Count; i++)
        {
            depth += events[i].D;
            double x = events[i].X;
            // The stretch from here to the next event has this coverage.
            double next = i + 1 < events.Count ? events[i + 1].X : x;
            if (i + 1 < events.Count && next <= x)
            {
                // Several events at one position: the stretch that counts starts after the last of them.
                continue;
            }

            bool qualifies = depth <= allowed && i + 1 < events.Count;
            if (qualifies && !open)
            {
                start = x;
                open = true;
            }
            else if (!qualifies && open)
            {
                if (x - start >= minWidth)
                {
                    result.Add((start, x));
                }

                open = false;
            }
        }

        if (open && events[^1].X - start >= minWidth)
        {
            result.Add((start, events[^1].X));
        }

        // Trim to the interior: a stretch that touches the outer edge of the text is not between two columns.
        double min = events[0].X;
        double max = events[^1].X;
        result.RemoveAll(g => g.Item1 <= min + 0.01 || g.Item2 >= max - 0.01);
        return result;
    }

    /// <summary>Segments covering <paramref name="x"/>: those that start at or before it minus those that ended before it.</summary>
    private static int Count(double[] ls, double[] rs, double x) => Upper(ls, x) - Lower(rs, x);

    /// <summary>Number of values at or below <paramref name="x"/>.</summary>
    private static int Upper(double[] a, double x)
    {
        int lo = 0;
        int hi = a.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (a[mid] <= x)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    /// <summary>Number of values below <paramref name="x"/>.</summary>
    private static int Lower(double[] a, double x)
    {
        int lo = 0;
        int hi = a.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (a[mid] < x)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    private static double Percentile(List<double> v, double p)
    {
        if (v.Count == 0)
        {
            return 0;
        }

        var s = new List<double>(v);
        s.Sort();
        return s[Math.Min(s.Count - 1, (int)(p * (s.Count - 1) + 0.5))];
    }

    /// <summary>Vertical positions of rules and shaded bands that run across most of the table, which separate rows whatever the spacing of the text.</summary>
    private List<double> Boundaries(double left, double right, double top, double bottom)
    {
        var result = new List<double>();
        if (_rulings is null)
        {
            return result;
        }

        double width = right - left;
        foreach (Rule h in _rulings.Horizontal)
        {
            if (h.Pos < top + 6 && h.Pos > bottom - 6 && Math.Min(h.To, right + 3) - Math.Max(h.From, left - 3) >= 0.6 * width)
            {
                result.Add(h.Pos);
            }
        }

        foreach (Fill f in _rulings.Fills)
        {
            if (f.Bottom < top + 6 && f.Top > bottom - 6 && Math.Min(f.Right, right + 3) - Math.Max(f.Left, left - 3) >= 0.6 * width && f.Top - f.Bottom < top - bottom + 12)
            {
                result.Add(f.Top);
                result.Add(f.Bottom);
            }
        }

        return result;
    }
}
