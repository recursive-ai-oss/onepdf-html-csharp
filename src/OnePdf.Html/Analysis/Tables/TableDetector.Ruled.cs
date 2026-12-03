namespace OnePdf.Html;

internal sealed partial class TableDetector
{
    private const int MaxRulesPerDirection = 3000;
    private const int MaxAtomicCells = 40_000;

    /// <summary>How close rules must be to be one: positions in points.</summary>
    private const double RuleTolerance = 1.5;

    /// <summary>The least height, in points, of a band between two rules that can be a row of its own.</summary>
    private const double MinRowBand = 4;

    // ---------------------------------------------------------------- ruled tables

    /// <summary>
    /// A table whose cells are drawn: horizontal and vertical rules that cross form a grid. The grid has at least two rows and two columns. Two grid
    /// cells are one cell when the rule between them is missing (ISO 32000-2 has no table drawing; this is how producers draw spans).
    /// </summary>
    private void FindRuled(List<Grid> grids)
    {
        if (_rulings is null)
        {
            return;
        }

        List<Rule> hs = MergeRules(_rulings.Horizontal);
        List<Rule> vs = MergeRules(_rulings.Vertical);
        if (hs.Count < 2 || vs.Count < 2)
        {
            return;
        }

        if (hs.Count > MaxRulesPerDirection || vs.Count > MaxRulesPerDirection)
        {
            _a.DiagnosticList.Add(new PdfHtmlDiagnostic(PdfSeverity.Info, PdfHtmlDiagnosticSource.Converter, _a.PageIndex, "table-rules-limit", "the page has too many rules to look for ruled tables"));
            return;
        }

        // Rules that touch belong together.
        int nh = hs.Count;
        var parent = new int[nh + vs.Count];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        const double touch = 2.0;
        for (int i = 0; i < nh; i++)
        {
            Rule h = hs[i];
            for (int j = 0; j < vs.Count; j++)
            {
                Rule v = vs[j];
                if (v.Pos >= h.From - touch && v.Pos <= h.To + touch && h.Pos >= v.From - touch && h.Pos <= v.To + touch)
                {
                    int a = Find(i);
                    int b = Find(nh + j);
                    if (a != b)
                    {
                        parent[a] = b;
                    }
                }
            }
        }

        var comps = new SortedDictionary<int, (List<Rule> H, List<Rule> V)>();
        for (int i = 0; i < parent.Length; i++)
        {
            int root = Find(i);
            if (!comps.TryGetValue(root, out (List<Rule> H, List<Rule> V) c))
            {
                c = ([], []);
                comps[root] = c;
            }

            if (i < nh)
            {
                c.H.Add(hs[i]);
            }
            else
            {
                c.V.Add(vs[i - nh]);
            }
        }

        var taken = new HashSet<TableWord>();
        foreach ((List<Rule> h, List<Rule> v) in comps.Values)
        {
            if (h.Count < 2 || v.Count < 2)
            {
                continue;
            }

            Grid? g = GridFromRules(h, v, taken);
            if (g is not null)
            {
                grids.Add(g);
                foreach (GridCell c in g.Cells)
                {
                    foreach (TableWord w in c.Words)
                    {
                        taken.Add(w);
                    }
                }
            }
        }
    }

    private Grid? GridFromRules(List<Rule> hs, List<Rule> vs, HashSet<TableWord> taken)
    {
        List<double> xs = Cluster(vs.Select(static v => v.Pos));
        List<double> ys = Cluster(hs.Select(static h => h.Pos));

        // Rules that run past the outermost crossing rules stand for edges that were not drawn.
        double minFrom = hs.Min(static h => h.From);
        double maxTo = hs.Max(static h => h.To);
        double minV = vs.Min(static v => v.From);
        double maxV = vs.Max(static v => v.To);
        bool openLeft = minFrom < xs[0] - 3;
        bool openRight = maxTo > xs[^1] + 3;
        bool openBottom = minV < ys[0] - 3;
        bool openTop = maxV > ys[^1] + 3;
        if (openLeft)
        {
            xs.Insert(0, minFrom);
        }

        if (openRight)
        {
            xs.Add(maxTo);
        }

        if (openBottom)
        {
            ys.Insert(0, minV);
        }

        if (openTop)
        {
            ys.Add(maxV);
        }

        // Two rules a few points apart with no text between them (a line drawn twice, a frame and the edge of shading) bound no row: the band is too thin
        // to hold a line of text.
        for (int k = ys.Count - 2; k >= 1; k--)
        {
            double lo = ys[k];
            double hi = ys[k + 1];
            if (hi - lo < MinRowBand && !_words.Any(w => w.Cy > lo && w.Cy < hi))
            {
                ys.RemoveAt(k);
            }
        }

        int cols = xs.Count - 1;
        int rows = ys.Count - 1;
        if (cols < 2 || rows < 2 || (long)cols * rows > MaxAtomicCells)
        {
            return null;
        }

        // Rows count from the top.
        double[] yd = new double[ys.Count];
        for (int i = 0; i < ys.Count; i++)
        {
            yd[i] = ys[ys.Count - 1 - i];
        }

        // Coverage of the edges by rules.
        double VCover(int xi, double y0, double y1)
        {
            if ((xi == 0 && openLeft) || (xi == cols && openRight))
            {
                return 1;
            }

            return Cover(vs, xs[xi], y0, y1);
        }

        double HCover(int yi, double x0, double x1)
        {
            if ((yi == 0 && openTop) || (yi == rows && openBottom))
            {
                return 1;
            }

            return Cover(hs, yd[yi], x0, x1);
        }

        var parent = new int[rows * cols];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
            {
                parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (c + 1 < cols && VCover(c + 1, yd[r + 1], yd[r]) < 0.5)
                {
                    Union((r * cols) + c, (r * cols) + c + 1);
                }

                if (r + 1 < rows && HCover(r + 1, xs[c], xs[c + 1]) < 0.5)
                {
                    Union((r * cols) + c, ((r + 1) * cols) + c);
                }
            }
        }

        // Merged areas must be rectangles; a ragged area falls back to separate cells.
        var minR = new int[rows * cols];
        var maxR = new int[rows * cols];
        var minC = new int[rows * cols];
        var maxC = new int[rows * cols];
        var size = new int[rows * cols];
        for (int i = 0; i < minR.Length; i++)
        {
            minR[i] = int.MaxValue;
            minC[i] = int.MaxValue;
            maxR[i] = -1;
            maxC[i] = -1;
        }

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int root = Find((r * cols) + c);
                minR[root] = Math.Min(minR[root], r);
                maxR[root] = Math.Max(maxR[root], r);
                minC[root] = Math.Min(minC[root], c);
                maxC[root] = Math.Max(maxC[root], c);
                size[root]++;
            }
        }

        var g = new Grid { Rows = rows, Cols = cols, Ruled = true, L = xs[0], R = xs[^1], B = ys[0], T = ys[^1], ColL = new double[cols], ColR = new double[cols], RowT = new double[rows], RowB = new double[rows] };
        for (int c = 0; c < cols; c++)
        {
            g.ColL[c] = xs[c];
            g.ColR[c] = xs[c + 1];
        }

        for (int r = 0; r < rows; r++)
        {
            g.RowT[r] = yd[r];
            g.RowB[r] = yd[r + 1];
        }

        var cellOf = new GridCell?[rows * cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int root = Find((r * cols) + c);
                bool rect = size[root] == (maxR[root] - minR[root] + 1) * (maxC[root] - minC[root] + 1);
                int key = rect ? root : (r * cols) + c;
                if (cellOf[key] is null)
                {
                    GridCell cell = rect
                        ? new GridCell { Row = minR[root], Col = minC[root], RowSpan = maxR[root] - minR[root] + 1, ColSpan = maxC[root] - minC[root] + 1 }
                        : new GridCell { Row = r, Col = c };
                    cellOf[key] = cell;
                    g.Cells.Add(cell);
                }

                cellOf[(r * cols) + c] = cellOf[key];
            }
        }

        // Words go to the cell their centre is in.
        int wordCount = 0;
        foreach (TableWord w in _words)
        {
            if (taken.Contains(w) || w.Cx < xs[0] || w.Cx > xs[^1] || w.Cy < ys[0] || w.Cy > ys[^1])
            {
                continue;
            }

            int c = Locate(xs, w.Cx);
            int r = LocateDesc(yd, w.Cy);
            if (c < 0 || r < 0)
            {
                continue;
            }

            cellOf[(r * cols) + c]!.Words.Add(w);
            wordCount++;
        }

        return wordCount >= 4 ? g : null;
    }

    private static double Cover(List<Rule> rules, double pos, double from, double to)
    {
        double len = to - from;
        if (len <= 0)
        {
            return 1;
        }

        double sum = 0;
        foreach (Rule r in rules)
        {
            if (Math.Abs(r.Pos - pos) <= RuleTolerance + 0.5)
            {
                sum += Math.Max(0, Math.Min(r.To, to) - Math.Max(r.From, from));
            }
        }

        return Math.Min(1, sum / len);
    }

    private static int Locate(List<double> xs, double x)
    {
        for (int i = 0; i < xs.Count - 1; i++)
        {
            if (x >= xs[i] && x <= xs[i + 1])
            {
                return i;
            }
        }

        return -1;
    }

    private static int LocateDesc(double[] yd, double y)
    {
        for (int i = 0; i < yd.Length - 1; i++)
        {
            if (y <= yd[i] && y >= yd[i + 1])
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Sorted distinct positions, values within <see cref="RuleTolerance"/> of the first of a group counted as one.</summary>
    private static List<double> Cluster(IEnumerable<double> values)
    {
        var v = values.ToList();
        v.Sort();
        var result = new List<double>();
        double sum = 0;
        int n = 0;
        double start = 0;
        foreach (double x in v)
        {
            if (n > 0 && x - start <= RuleTolerance)
            {
                sum += x;
                n++;
                continue;
            }

            if (n > 0)
            {
                result.Add(sum / n);
            }

            start = x;
            sum = x;
            n = 1;
        }

        if (n > 0)
        {
            result.Add(sum / n);
        }

        return result;
    }

    /// <summary>Joins rules that lie on one line and touch or overlap; drops rules too short to be part of a table.</summary>
    private static List<Rule> MergeRules(List<Rule> rules)
    {
        var sorted = rules.OrderBy(static r => r.Pos).ThenBy(static r => r.From).ToList();
        var result = new List<Rule>();
        int i = 0;
        while (i < sorted.Count)
        {
            int j = i;
            double start = sorted[i].Pos;
            while (j < sorted.Count && sorted[j].Pos - start <= RuleTolerance)
            {
                j++;
            }

            var group = sorted.GetRange(i, j - i).OrderBy(static r => r.From).ToList();
            double pos = group.Average(static r => r.Pos);
            double from = group[0].From;
            double to = group[0].To;
            double width = group[0].Width;
            for (int k = 1; k < group.Count; k++)
            {
                if (group[k].From <= to + 2)
                {
                    to = Math.Max(to, group[k].To);
                    width = Math.Max(width, group[k].Width);
                }
                else
                {
                    Add(result, pos, from, to, width);
                    from = group[k].From;
                    to = group[k].To;
                    width = group[k].Width;
                }
            }

            Add(result, pos, from, to, width);
            i = j;
        }

        return result;

        static void Add(List<Rule> list, double pos, double from, double to, double width)
        {
            if (to - from >= 6)
            {
                list.Add(new Rule(pos, from, to, width));
            }
        }
    }
}
