namespace OnePdf.Html;

internal sealed partial class TableDetector
{
    /// <summary>The most header rows a table may have.</summary>
    private const int MaxHeaderRows = 4;

    // ---------------------------------------------------------------- header rows and columns

    /// <summary>
    /// Decides how many rows from the top are header rows, from the first of these that applies: bold type that the body does not share; a rule under the
    /// first rows (when not every row has one); a shaded band that the next row does not have; larger type; text above columns of numbers.
    /// </summary>
    private int DetectHeaderRows(Grid g, GridCell?[,] at, Dictionary<GridCell, string> texts, Dictionary<GridCell, List<TableWord>> ordered)
    {
        int n = g.Rows;
        if (n < 2)
        {
            return 0;
        }

        int max = Math.Min(MaxHeaderRows, n - 1);
        var rowWords = new List<TableWord>[n];
        for (int r = 0; r < n; r++)
        {
            rowWords[r] = [];
        }

        foreach (GridCell c in g.Cells)
        {
            rowWords[c.Row].AddRange(c.Words);
        }

        // 1. Bold type.
        int prefix = 0;
        for (int r = 0; r < max; r++)
        {
            if (rowWords[r].Count == 0 || BoldShare(rowWords[r]) < 0.8)
            {
                break;
            }

            prefix++;
        }

        // A bold row with one cell at the end of the prefix names the section that begins ("EXPORTS"); it is not a column header.
        while (prefix > 1 && FilledCells(g, prefix - 1) <= 1)
        {
            prefix--;
        }

        if (prefix > 0)
        {
            var body = new List<TableWord>();
            for (int r = prefix; r < n; r++)
            {
                body.AddRange(rowWords[r]);
            }

            if (body.Count == 0 || BoldShare(body) <= 0.4)
            {
                return prefix;
            }
        }

        // 2. A rule under the first rows, unless every row has one (rules under every row say nothing about the header).
        if (_rulings is not null && !g.Ruled)
        {
            int first = -1;
            int count = 0;
            double width = g.R - g.L;
            var ruled = new bool[n - 1];
            for (int r = 0; r < n - 1; r++)
            {
                double yb = g.RowB[r];
                double yn = g.RowT[r + 1];
                foreach (Rule h in _rulings.Horizontal)
                {
                    if (h.Pos >= Math.Min(yb, yn) - 3 && h.Pos <= Math.Max(yb, yn) + 3 && Math.Min(h.To, g.R + 3) - Math.Max(h.From, g.L - 3) >= 0.6 * width)
                    {
                        ruled[r] = true;
                        break;
                    }
                }

                if (ruled[r])
                {
                    count++;
                    if (first < 0)
                    {
                        first = r;
                    }
                }
            }

            if (first >= 0 && first < max && count < n - 1)
            {
                // Each header row of a table with several of them may carry its own rule; a run of ruled rows from the first is all header.
                int end = first;
                while (end + 1 < max && ruled[end + 1])
                {
                    end++;
                }

                return end + 1;
            }
        }

        // 3. A shaded band on the first rows that the row after them lacks.
        if (_rulings is not null)
        {
            double s0 = RowShade(g, 0);
            if (s0 < 0.97)
            {
                int h = 1;
                while (h < max && Math.Abs(RowShade(g, h) - s0) < 0.03)
                {
                    h++;
                }

                if (Math.Abs(RowShade(g, h) - s0) > 0.06)
                {
                    return h;
                }
            }
        }

        // 4. Larger type.
        var sizes = new List<double>();
        for (int r = 1; r < n; r++)
        {
            foreach (TableWord w in rowWords[r])
            {
                sizes.Add(w.Size);
            }
        }

        if (rowWords[0].Count > 0 && sizes.Count > 0)
        {
            double body = Median(sizes);
            double head = Median([.. rowWords[0].Select(static w => w.Size)]);
            if (head >= body * 1.12)
            {
                return 1;
            }
        }

        // 5. Words above columns of numbers.
        if (n >= 3)
        {
            int numericCols = 0;
            int headerOver = 0;
            var numericColumns = new List<int>();
            for (int k = 0; k < g.Cols; k++)
            {
                int num = 0;
                int all = 0;
                for (int r = 1; r < n; r++)
                {
                    GridCell? c = at[r, k];
                    if (c is null || c.Row != r || c.ColSpan != 1 || !texts.TryGetValue(c, out string? t) || t.Length == 0)
                    {
                        continue;
                    }

                    all++;
                    if (IsNumeric(t))
                    {
                        num++;
                    }
                }

                if (all >= 2 && num >= 0.8 * all)
                {
                    numericCols++;
                    numericColumns.Add(k);
                    GridCell? top = at[0, k];
                    if (top is null && n >= 4)
                    {
                        // A group header over several columns leaves this place empty in the first row; the row below names the column.
                        top = at[1, k];
                    }

                    if (top is not null && top.Row <= 1 && texts.TryGetValue(top, out string? tt) && tt.Length > 0 && !IsNumeric(tt))
                    {
                        headerOver++;
                    }
                }
            }

            if (numericCols >= 1 && headerOver >= Math.Max(1, (numericCols * 6 + 9) / 10) && numericCols * 3 >= g.Cols)
            {
                // Further rows that also have words, not numbers, above the numbers are header rows too.
                int h = 1;
                while (h < max && IsTextOverNumbers(g, at, texts, h, numericColumns))
                {
                    h++;
                }

                return h;
            }
        }

        return 0;
    }

    private static int FilledCells(Grid g, int row)
    {
        int n = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Row == row && c.Words.Count > 0)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>True when the row has text in at least one column of numbers and a number in none.</summary>
    private static bool IsTextOverNumbers(Grid g, GridCell?[,] at, Dictionary<GridCell, string> texts, int row, List<int> numericColumns)
    {
        int words = 0;
        foreach (int k in numericColumns)
        {
            GridCell? c = at[row, k];
            if (c is null || c.Row != row || !texts.TryGetValue(c, out string? t) || t.Length == 0)
            {
                continue;
            }

            if (IsNumeric(t))
            {
                return false;
            }

            words++;
        }

        return words > 0;
    }

    private static double BoldShare(List<TableWord> words)
    {
        if (words.Count == 0)
        {
            return 0;
        }

        int b = 0;
        foreach (TableWord w in words)
        {
            if (w.Bold)
            {
                b++;
            }
        }

        return (double)b / words.Count;
    }

    /// <summary>The shade of the band behind a row (0 black to 1 white), taken from a filled area that covers most of the table's width and the row's centre; 1 when there is none.</summary>
    private double RowShade(Grid g, int row)
    {
        if (_rulings is null || row >= g.Rows)
        {
            return 1;
        }

        double cy = (g.RowT[row] + g.RowB[row]) / 2;
        double width = g.R - g.L;
        foreach (Fill f in _rulings.Fills)
        {
            if (cy >= f.Bottom && cy <= f.Top && Math.Min(f.Right, g.R + 3) - Math.Max(f.Left, g.L - 3) >= 0.6 * width && f.Top - f.Bottom < (g.T - g.B))
            {
                return f.Shade;
            }
        }

        return 1;
    }

    /// <summary>A header column: the first column of the body, in bold where the rest of the body is not.</summary>
    private static int DetectHeaderColumns(Grid g, int headerRows, Dictionary<GridCell, List<TableWord>> ordered)
    {
        var first = new List<TableWord>();
        var rest = new List<TableWord>();
        int cells = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Row < headerRows)
            {
                continue;
            }

            if (c.Col == 0 && c.ColSpan == 1)
            {
                if (c.Words.Count > 0)
                {
                    cells++;
                }

                first.AddRange(c.Words);
            }
            else
            {
                rest.AddRange(c.Words);
            }
        }

        return cells >= 2 && first.Count > 0 && BoldShare(first) >= 0.8 && BoldShare(rest) <= 0.3 ? 1 : 0;
    }

    // ---------------------------------------------------------------- refusals

    /// <summary>Whether the grid is a table. Ruled grids need little: two rows, two columns and some text. Grids of aligned words must also not read like a form, a contents list, a bulleted list or columns of prose.</summary>
    private bool Accept(Grid g, GridCell?[,] at, Dictionary<GridCell, string> texts, Dictionary<GridCell, List<TableWord>> ordered, int headerRows)
    {
        int nonEmpty = 0;
        int words = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count > 0)
            {
                nonEmpty++;
                words += c.Words.Count;
            }
        }

        if (g.Ruled || g.Recognised)
        {
            // The grid lines of a chart make many cells of which only the axis labels hold text.
            if (g.Ruled && g.Rows * g.Cols >= 30)
            {
                int ring = 0;
                int texted = 0;
                foreach (GridCell c in g.Cells)
                {
                    if (c.Words.Count > 0 && texts[c].Trim().Length > 0)
                    {
                        texted++;
                    }

                    if (c.Words.Count > 0 && texts[c].Trim().Length > 0 && (c.Row == 0 || c.Col == 0 || c.Row + c.RowSpan == g.Rows || c.Col + c.ColSpan == g.Cols))
                    {
                        ring++;
                    }
                }

                // Axis labels sit on the outer ring of the grid.
                if (texted < 0.15 * g.Rows * g.Cols || (texted < 0.3 * g.Rows * g.Cols && ring >= 0.6 * texted))
                {
                    return false;
                }
            }

            return nonEmpty >= 3 && words >= 4;
        }

        // Two rows are enough only for a header and one row of at least three columns, such as the last page of a long table.
        if (g.Rows < 2 || nonEmpty < 6 || (g.Rows == 2 && (headerRows != 1 || g.Cols < 3)))
        {
            return false;
        }

        // Words laid out by chance (a chart's labels beside bullets) fill the grid they are placed on only in patches; a table fills most of its places.
        double filled = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count > 0)
            {
                filled += c.RowSpan * c.ColSpan;
            }
        }

        if (filled < 0.5 * g.Rows * g.Cols)
        {
            return false;
        }

        // Rows that hold at least two cells of their own.
        var cellsInRow = new int[g.Rows];
        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count > 0)
            {
                cellsInRow[c.Row]++;
            }
        }

        int multi = cellsInRow.Count(static v => v >= 2);
        if (multi < 0.6 * g.Rows)
        {
            return false;
        }

        // Label and value lines: cells that end with a colon.
        int colon = 0;
        var counts = new List<double>();
        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count == 0)
            {
                continue;
            }

            if (texts[c].EndsWith(':'))
            {
                colon++;
            }

            if (c.Row >= headerRows)
            {
                counts.Add(c.Words.Count);
            }
        }

        if (colon >= 0.3 * nonEmpty)
        {
            return false;
        }

        // Prose: cells of running text, as in two columns of an article.
        if (Median(counts) >= 7)
        {
            return false;
        }

        // Columns of running text (an article set in columns) read as rows only because the lines of the columns share baselines. Their lines fill the
        // column's width, and a line that goes on from the one above starts in lower case. Rules or shading around the text say it is a table after all.
        bool support = HasSupport(g);
        if (!support && ProseColumns(g, headerRows, texts) >= 2)
        {
            return false;
        }

        // A list: the first column (the last, in right-to-left text) holds markers.
        int markers = 0;
        int first = 0;
        int markerColumn = IsRightToLeft(g) ? g.Cols - 1 : 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Col == markerColumn && c.Words.Count > 0)
            {
                first++;
                if (IsMarker(texts[c]))
                {
                    markers++;
                }
            }
        }

        if (first >= 2 && markers >= 0.7 * first)
        {
            return false;
        }

        // Two columns say little: a header, or rules or shading, must show that this is a table and not label and value lines or a contents list.
        if (g.Cols == 2 && headerRows == 0 && (!support || g.Rows < 4))
        {
            return false;
        }

        // Cells of a column line up on one edge or on their centres.
        if (Alignment(g) < 0.65)
        {
            return false;
        }

        return true;
    }

    /// <summary>How many columns look like running text: about four or more words per line, lines that mostly fill the column, or lines that go on in lower case.</summary>
    private static int ProseColumns(Grid g, int headerRows, Dictionary<GridCell, string> texts)
    {
        int prose = 0;
        for (int k = 0; k < g.Cols; k++)
        {
            var widths = new List<double>();
            var words = new List<double>();
            int cells = 0;
            int lower = 0;
            foreach (GridCell c in g.Cells)
            {
                if (c.Col != k || c.ColSpan != 1 || c.Row < headerRows || c.Words.Count == 0)
                {
                    continue;
                }

                cells++;
                widths.Add(c.Words.Max(static w => w.R) - c.Words.Min(static w => w.L));
                words.Add(c.Words.Count);
                string t = texts[c];
                if (t.Length > 0 && char.IsLower(t[0]))
                {
                    lower++;
                }
            }

            if (cells < 3)
            {
                continue;
            }

            double max = widths.Max();
            int full = widths.Count(w => w >= 0.85 * max);
            bool fills = Median(words) >= 4 && full >= 0.6 * cells;
            double lowerShare = (double)lower / cells;
            bool flows = lowerShare >= 0.35 && lowerShare <= 0.9 && Median(words) >= 3;
            if (fills || flows)
            {
                prose++;
            }
        }

        return prose;
    }

    private static bool IsMarker(string text)
    {
        if (text.Length == 0 || text.Length > 6)
        {
            return false;
        }

        if (text.Length == 1)
        {
            return !char.IsLetterOrDigit(text[0]);
        }

        char last = text[^1];
        if (last is not ('.' or ')'))
        {
            return false;
        }

        for (int i = 0; i < text.Length - 1; i++)
        {
            if (!char.IsLetterOrDigit(text[i]) && text[i] != '(')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rules under rows or shaded bands inside the table: something besides the words that shows a table.</summary>
    private bool HasSupport(Grid g)
    {
        if (_rulings is null)
        {
            return false;
        }

        double width = g.R - g.L;
        foreach (Rule h in _rulings.Horizontal)
        {
            if (h.Pos >= g.B - 6 && h.Pos <= g.T + 6 && Math.Min(h.To, g.R + 3) - Math.Max(h.From, g.L - 3) >= 0.5 * width)
            {
                return true;
            }
        }

        foreach (Fill f in _rulings.Fills)
        {
            if (f.Top >= g.B && f.Bottom <= g.T && Math.Min(f.Right, g.R + 3) - Math.Max(f.Left, g.L - 3) >= 0.5 * width && f.Shade < 0.97)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The share of cells that sit on their column's most common left edge, right edge or centre, averaged over columns with at least three cells.</summary>
    private static double Alignment(Grid g)
    {
        double sum = 0;
        int cols = 0;
        for (int k = 0; k < g.Cols; k++)
        {
            var ls = new List<double>();
            var rs = new List<double>();
            var cs = new List<double>();
            foreach (GridCell c in g.Cells)
            {
                if (c.Col != k || c.ColSpan != 1 || c.Words.Count == 0)
                {
                    continue;
                }

                double l = c.Words.Min(static w => w.L);
                double r = c.Words.Max(static w => w.R);
                // Only the first line of a cell has its words at the cell's edge.
                TableWord top = c.Words.OrderByDescending(static w => w.Cy).First();
                var firstLine = c.Words.Where(w => Math.Abs(w.Cy - top.Cy) < 0.5 * top.Height).ToList();
                l = firstLine.Min(static w => w.L);
                r = firstLine.Max(static w => w.R);
                ls.Add(l);
                rs.Add(r);
                cs.Add((l + r) / 2);
            }

            if (ls.Count < 3)
            {
                continue;
            }

            double best = Math.Max(Mode(ls, 2.5), Math.Max(Mode(rs, 2.5), Mode(cs, 3)));
            sum += best / ls.Count;
            cols++;
        }

        return cols == 0 ? 1 : sum / cols;
    }

    /// <summary>The size of the largest group of values within <paramref name="tol"/> of one another.</summary>
    private static double Mode(List<double> values, double tol)
    {
        var v = new List<double>(values);
        v.Sort();
        int best = 0;
        int j = 0;
        for (int i = 0; i < v.Count; i++)
        {
            while (v[i] - v[j] > tol)
            {
                j++;
            }

            best = Math.Max(best, i - j + 1);
        }

        return best;
    }

    // ---------------------------------------------------------------- spans the words cannot show directly

    /// <summary>
    /// In an unruled table a header whose words sit close together reads as one segment across several columns. In the last header row, whose cells are
    /// the labels of single columns, such a cell is split when each of its words lies inside one column.
    /// </summary>
    private static void SplitHeaderSegments(Grid g, GridCell?[,] at, int headerRows, Dictionary<GridCell, string> texts, Dictionary<GridCell, List<TableWord>> ordered)
    {
        if (headerRows < 1)
        {
            return;
        }

        int r = headerRows - 1;
        for (int k = 0; k < g.Cols; k++)
        {
            GridCell? c = at[r, k];
            if (c is null || c.Row != r || c.Col != k || c.ColSpan < 2 || c.RowSpan != 1 || c.Words.Count < 2)
            {
                continue;
            }

            var groups = new SortedDictionary<int, List<TableWord>>();
            bool ok = true;
            int previous = -1;
            foreach (TableWord w in c.Words.OrderBy(static w => w.L))
            {
                // The column whose edge or centre the word sits on: headers are set flush left, flush right or centred over their column.
                int col = -1;
                double best = double.MaxValue;
                for (int kk = c.Col; kk < c.Col + c.ColSpan && kk < g.Cols; kk++)
                {
                    double mid = (g.ColL[kk] + g.ColR[kk]) / 2;
                    double dist = Math.Min(Math.Abs(w.L - g.ColL[kk]), Math.Min(Math.Abs(w.R - g.ColR[kk]), Math.Abs(w.Cx - mid)));
                    if (dist < best)
                    {
                        best = dist;
                        col = kk;
                    }
                }

                if (col < 0 || best > 0.25 * (g.ColR[col] - g.ColL[col]) + 1.5 || (previous >= 0 && col < previous))
                {
                    ok = false;
                    break;
                }

                previous = col;
                if (!groups.TryGetValue(col, out List<TableWord>? list))
                {
                    groups[col] = list = [];
                }

                list.Add(w);
            }

            if (!ok || groups.Count < 2)
            {
                continue;
            }

            int span = c.ColSpan;
            for (int kk = c.Col; kk < c.Col + span; kk++)
            {
                at[r, kk] = null;
            }

            c.Words.Clear();
            bool firstGroup = true;
            foreach ((int col, List<TableWord> words) in groups)
            {
                GridCell cell = c;
                if (!firstGroup)
                {
                    cell = new GridCell { Row = r, Header = c.Header };
                    g.Cells.Add(cell);
                }

                firstGroup = false;
                cell.Col = col;
                cell.ColSpan = 1;
                cell.Words.AddRange(words);
                at[r, col] = cell;
                List<TableWord> inOrder = OrderWords(cell.Words);
                ordered[cell] = inOrder;
                texts[cell] = JoinText(inOrder);
            }
        }
    }

    /// <summary>
    /// In an unruled header of several rows, a cell followed by empty places that the row below fills with cells spans those places; a cell with empty
    /// places below it in every header row spans down.
    /// </summary>
    private static void InferHeaderSpans(Grid g, GridCell?[,] at, int headerRows, bool rtl)
    {
        for (int r = 0; r < headerRows; r++)
        {
            for (int k = 0; k < g.Cols; k++)
            {
                GridCell? c = at[r, k];
                if (c is null || c.Row != r || c.Col != k || c.Words.Count == 0)
                {
                    continue;
                }

                if (r + 1 < headerRows)
                {
                    // A cell starts at its reading edge: the empty places it spans lie to its right, or to its left in right-to-left text.
                    int next = rtl ? c.Col - 1 : k + c.ColSpan;
                    while (next >= 0 && next < g.Cols && at[r, next] is null && at[r + 1, next] is { Words.Count: > 0 })
                    {
                        at[r, next] = c;
                        c.ColSpan++;
                        if (rtl)
                        {
                            c.Col = next;
                            next--;
                        }
                        else
                        {
                            next++;
                        }
                    }
                }
            }
        }

        for (int r = 0; r < headerRows - 1; r++)
        {
            for (int k = 0; k < g.Cols; k++)
            {
                GridCell? c = at[r, k];
                if (c is null || c.Row != r || c.Col != k || c.Words.Count == 0 || c.RowSpan != 1)
                {
                    continue;
                }

                bool free = true;
                for (int rr = r + 1; rr < headerRows && free; rr++)
                {
                    for (int kk = k; kk < k + c.ColSpan; kk++)
                    {
                        if (at[rr, kk] is not null)
                        {
                            free = false;
                            break;
                        }
                    }
                }

                if (free)
                {
                    c.RowSpan = headerRows - r;
                    for (int rr = r + 1; rr < headerRows; rr++)
                    {
                        for (int kk = k; kk < k + c.ColSpan; kk++)
                        {
                            at[rr, kk] = c;
                        }
                    }
                }
            }
        }
    }

    /// <summary>In an unruled body, a blank place in the first column under a filled one means the filled cell spans down (a group label over several rows).</summary>
    private static void InferBodyRowSpans(Grid g, GridCell?[,] at, int headerRows)
    {
        for (int r = headerRows + 1; r < g.Rows; r++)
        {
            if (at[r, 0] is not null)
            {
                continue;
            }

            GridCell? above = at[r - 1, 0];
            if (above is null || above.Words.Count == 0 || above.ColSpan != 1 || above.Row < headerRows)
            {
                continue;
            }

            bool other = false;
            for (int k = 1; k < g.Cols; k++)
            {
                if (at[r, k] is { Words.Count: > 0 })
                {
                    other = true;
                    break;
                }
            }

            if (other)
            {
                above.RowSpan = r - above.Row + 1;
                at[r, 0] = above;
            }
        }
    }
}
