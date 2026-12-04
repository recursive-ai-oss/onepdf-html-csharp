namespace OnePdf.Html;

internal sealed partial class TableDetector
{
    /// <summary>A ruled grid with this many curves or slanted strokes inside it is art, not a table.</summary>
    private const int ArtMarks = 10;

    /// <summary>A grid under pictures that cover this share of it is a picture with a frame, not a table.</summary>
    private const double PictureCover = 0.3;

    /// <summary>A ruled grid whose text fills less than this share of the boxes it stands in, as labels, is a form.</summary>
    private const double FormInk = 0.35;

    /// <summary>The same for a regular grid, where it takes less text to be a table.</summary>
    private const double FormSparseInk = 0.2;

    /// <summary>A ruled grid this share of the page or more is a whole page of boxes.</summary>
    private const double PageForm = 0.4;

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

    /// <summary>
    /// The header columns for the body rows, as grid columns: the first column when it is set in bold where the rest of the body is not, and, when the table has
    /// no header rows, every further column of single cells that is bold and made of words too (a list of facts laid out as two or three pairs of label and
    /// value per row).
    /// </summary>
    private static List<int> DetectHeaderColumns(Grid g, int headerRows)
    {
        var result = new List<int>();
        if (!IsHeaderColumn(g, headerRows, [0], 0, requireWords: false))
        {
            return result;
        }

        result.Add(0);
        if (headerRows == 0)
        {
            // Another label column sits after at least one value column, so that two bold columns side by side stay one block of text.
            for (int c = 2; c < g.Cols; c++)
            {
                if (IsHeaderColumn(g, headerRows, [.. result, c], c, requireWords: true))
                {
                    result.Add(c);
                }
            }
        }

        return result;
    }

    /// <summary>Whether column <paramref name="column"/> holds at least two single cells, in bold, while the cells outside <paramref name="headers"/> are not.</summary>
    private static bool IsHeaderColumn(Grid g, int headerRows, List<int> headers, int column, bool requireWords)
    {
        var first = new List<TableWord>();
        var rest = new List<TableWord>();
        int cells = 0;
        int wordCells = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Row < headerRows)
            {
                continue;
            }

            if (c.Col == column && c.ColSpan == 1)
            {
                if (c.Words.Count > 0)
                {
                    cells++;
                    if (c.Words.Any(static w => w.Source.Text.Any(char.IsLetter)))
                    {
                        wordCells++;
                    }
                }

                first.AddRange(c.Words);
            }
            else if (!headers.Contains(c.Col) || c.ColSpan > 1)
            {
                rest.AddRange(c.Words);
            }
        }

        return cells >= 2 && first.Count > 0 && BoldShare(first) >= 0.8 && BoldShare(rest) <= 0.3 && (!requireWords || wordCells == cells);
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
            // A map, a chart or a diagram drawn with lines and boxes makes grids too: many curves or slanted strokes inside it, or a picture under it, say
            // the lines are not a table's.
            if (g.Ruled && !g.Recognised && (LooksLikeArt(g) || LooksLikeKey(g) || TextCrossesGrid(g)))
            {
                return false;
            }

            // The boxes of a form are drawn as a grid too, but a form is not a table: each box holds a label over room to write in, and the labels do not
            // line up into columns of values. They read best as the labels they are, in the order of the page.
            if (g.Ruled && !g.Recognised && LooksLikeForm(g, texts))
            {
                foreach (GridCell c in g.Cells)
                {
                    int lastCol = Math.Min(g.Cols - 1, c.Col + c.ColSpan - 1);
                    int lastRow = Math.Min(g.Rows - 1, c.Row + c.RowSpan - 1);
                    _formBoxes.Add(_frame.Unmap(new PdfRectangle(g.ColL[c.Col], g.RowB[lastRow], g.ColR[lastCol], g.RowT[c.Row])));
                }

                return false;
            }

            // The grid lines of a chart make many cells of which only the axis labels hold text.
            if (g.Ruled && g.Rows * g.Cols >= 30)
            {
                int axis = 0;
                int texted = 0;
                foreach (GridCell c in g.Cells)
                {
                    if (c.Words.Count > 0 && texts[c].Trim().Length > 0)
                    {
                        texted++;
                    }

                    // Axis labels sit on the outer ring of the grid.
                    if (c.Words.Count > 0 && texts[c].Trim().Length > 0 && (c.Row == 0 || c.Col == 0 || c.Row + c.RowSpan == g.Rows || c.Col + c.ColSpan == g.Cols))
                    {
                        axis++;
                    }
                }

                int labelled = g.Cells.Count(c => c.Col == 0 && c.Words.Count > 0 && texts[c].Trim().Length > 0);

                // Lines drawn over a few words (a figure's frame over the pieces of a sentence): a wide grid that holds a quarter of its places at most and a
                // fifth of the page's words at most. A table fills most of its places, or carries the page's text.
                if (g.Rows * g.Cols >= 100 && texted < 0.25 * g.Rows * g.Cols && g.Cells.Sum(static c => c.Words.Count) < 0.2 * _words.Count)
                {
                    return false;
                }

                if (texted < 0.15 * g.Rows * g.Cols || (texted < 0.3 * g.Rows * g.Cols && axis >= 0.6 * texted && labelled < 0.5 * g.Rows))
                {
                    return false;
                }
            }

            // Boxes to write in (the squares of a number to fill in, drawn as one grid next to its label): most cells are empty, in a grid only a row or two deep.
            if (g.Ruled && !g.Recognised && g.Rows <= 3 && nonEmpty < 0.35 * g.Cells.Count)
            {
                return false;
            }

            return nonEmpty >= 3 && words >= 4;
        }

        // Words set over a picture (labels on a slide, a map) are not a table.
        if (PictureShare(g) >= PictureCover)
        {
            return false;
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

        // Side-by-side boxes (cards on a slide): each column of text sits inside a filled box of its own that holds several lines, so what looks like rows
        // is only the lines of those boxes sharing baselines. A table with a few shaded columns has boxes in some of its columns, not in most.
        int boxes = ColumnBoxes(g);
        if (boxes >= 2 && boxes * 5 >= g.Cols * 4)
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

        // A contents list, numbered definitions, the brackets of a caption, equations set in parts, the strip over a journal's first page.
        if (LooksLikeListing(g, texts, support) || LooksLikeEquations(g, texts) || LooksLikeRunningStrip(g, texts, headerRows, support))
        {
            return false;
        }

        // A list: the first column (the last, in right-to-left text) holds markers; or line numbers, one to a line, counting up.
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

        if (CountsUp(g, markerColumn, texts))
        {
            return false;
        }

        // A few rows with no header, rules or shading (an equation set out in parts, scattered lines of verse, labels of a chart) are a table only when they
        // are mostly numbers or line up very exactly in four or more columns.
        if (headerRows == 0 && !support && g.Rows <= 4)
        {
            int numeric = 0;
            int others = 0;
            foreach (GridCell c in g.Cells)
            {
                if (c.Col != markerColumn && c.Words.Count > 0)
                {
                    others++;
                    if (IsNumeric(texts[c]))
                    {
                        numeric++;
                    }
                }
            }

            if (numeric < 0.5 * others && !(g.Cols >= 4 && Alignment(g) >= 0.95))
            {
                return false;
            }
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

    /// <summary>
    /// True for a ruled grid of form boxes: the text of its cells fills little of them (a label above the room for the answer) and the cells are
    /// sentence-long labels, or most of them start with a field number ("1. Name of ...", "13A. ..."). The cells of a data table hold a word or a number
    /// each, or fill their boxes.
    /// </summary>
    private bool LooksLikeForm(Grid g, Dictionary<GridCell, string> texts)
    {
        double area = 0;
        double ink = 0;
        int texted = 0;
        int labelled = 0;
        int sentences = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count == 0 || texts[c].Trim().Length == 0)
            {
                continue;
            }

            double ca = (g.ColR[Math.Min(g.Cols - 1, c.Col + c.ColSpan - 1)] - g.ColL[c.Col]) * (g.RowT[c.Row] - g.RowB[Math.Min(g.Rows - 1, c.Row + c.RowSpan - 1)]);
            double l = double.MaxValue, r = double.MinValue, b = double.MaxValue, t = double.MinValue;
            foreach (TableWord w in c.Words)
            {
                l = Math.Min(l, w.L);
                r = Math.Max(r, w.R);
                b = Math.Min(b, w.B);
                t = Math.Max(t, w.T);
            }

            area += ca;
            ink += (r - l) * (t - b);
            texted++;
            if (c.Words.Count >= 4)
            {
                sentences++;
            }

            if (StartsWithFieldNumber(texts[c].AsSpan().Trim()))
            {
                labelled++;
            }
        }

        // A questionnaire (a question column, then a column of boxes under YES and under NO) has a header row of short labels, one per column: a table.
        var top = g.Cells.Where(static c => c.Row == 0 && c.Words.Count > 0).ToList();
        if (top.Count >= 3 && top.Count >= g.Cols && top.All(static c => c.Words.Count <= 3))
        {
            return false;
        }

        // The boxes of a form have the sizes the questions need, so the grid is ragged: few cells for the rows and columns it is cut into. A regular matrix
        // of text boxes is a table unless its text barely fills them.
        bool ragged = g.Cells.Count <= 0.65 * g.Rows * g.Cols;
        if (texted >= 4 && (ragged ? ink < FormInk * area : ink < FormSparseInk * area) && (sentences >= 0.5 * texted || labelled >= 0.5 * texted))
        {
            return true;
        }

        // A whole page of boxes (a form's page, ruled from margin to margin): most of its cells are numbered fields ("1. Name of ...").
        bool pageSized = (g.R - g.L) * (g.T - g.B) >= PageForm * _pageH * _frame.Width;
        return pageSized && labelled >= 5 && labelled >= 0.4 * texted;
    }

    /// <summary>"1. Name", "13A. Are", "(2) Date", "a. Source": a field number or letter, a point or bracket, then a word after a space.</summary>
    private static bool StartsWithFieldNumber(ReadOnlySpan<char> t)
    {
        int i = 0;
        if (i < t.Length && t[i] == '(')
        {
            i++;
        }

        int digits = 0;
        while (i < t.Length && char.IsAsciiDigit(t[i]) && digits < 3)
        {
            i++;
            digits++;
        }

        if (digits == 0)
        {
            if (i < t.Length && char.IsAsciiLetterLower(t[i]))
            {
                i++;
            }
            else
            {
                return false;
            }
        }
        else if (i < t.Length && char.IsAsciiLetter(t[i]))
        {
            i++;
        }

        return i + 2 < t.Length && t[i] is '.' or ')' && t[i + 1] == ' ' && char.IsLetter(t[i + 2]);
    }

    /// <summary>True when many curves or slanted strokes, or a picture covering a good part of the grid, lie inside it.</summary>
    private bool LooksLikeArt(Grid g)
    {
        if (_rulings is null)
        {
            return false;
        }

        int art = 0;
        foreach (PdfRectangle a in _rulings.Art)
        {
            double cx = (a.Left + a.Right) / 2;
            double cy = (a.Bottom + a.Top) / 2;
            if (cx >= g.L && cx <= g.R && cy >= g.B && cy <= g.T && ++art >= ArtMarks)
            {
                return true;
            }
        }

        return PictureShare(g) >= PictureCover;
    }

    /// <summary>The share of the grid's area that pictures cover (pictures drawn over each other count more than once, up to the whole).</summary>
    private double PictureShare(Grid g)
    {
        if (_rulings is null)
        {
            return 0;
        }

        double area = Math.Max(1, (g.R - g.L) * (g.T - g.B));
        double sum = 0;
        foreach (PdfRectangle im in _rulings.Images)
        {
            double w = Math.Min(im.Right, g.R) - Math.Max(im.Left, g.L);
            double h = Math.Min(im.Top, g.T) - Math.Max(im.Bottom, g.B);
            if (w > 0 && h > 0)
            {
                sum += w * h;
            }
        }

        return Math.Min(1, sum / area);
    }

    /// <summary>How many columns have most of their cells, at least three lines of them, inside one filled rectangle that is no wider than the column (plus its padding).</summary>
    private int ColumnBoxes(Grid g)
    {
        if (_rulings is null || g.Rows < 3)
        {
            return 0;
        }

        int boxes = 0;
        for (int k = 0; k < g.Cols; k++)
        {
            var cells = g.Cells.Where(c => c.Col == k && c.ColSpan == 1 && c.Words.Count > 0).ToList();
            if (cells.Count < 3)
            {
                continue;
            }

            double l = cells.Min(c => c.Words.Min(static w => w.L));
            double r = cells.Max(c => c.Words.Max(static w => w.R));
            foreach (Fill f in _rulings.Fills)
            {
                if (f.Shade > 0.97 || f.Left > l + 1 || f.Right < r - 1 || f.Right - f.Left > (r - l) * 1.6 + 24)
                {
                    continue;
                }

                int inside = cells.Count(c =>
                {
                    double cy = c.Words.Average(static w => w.Cy);
                    return cy >= f.Bottom && cy <= f.Top;
                });
                if (inside >= 3 && inside >= 0.8 * cells.Count)
                {
                    boxes++;
                    break;
                }
            }
        }

        return boxes;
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
                // Words per line: a cell of stacked single words (three ranks, three percentages) is not a line of running text.
                words.Add((double)c.Words.Count / LineCount(c.Words));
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

    /// <summary>How many baselines the words of a cell stand on (at least 1).</summary>
    private static int LineCount(List<TableWord> words)
    {
        var cys = words.Select(static w => w.Cy).OrderByDescending(static v => v).ToList();
        int lines = 1;
        double last = cys[0];
        double size = words.Average(static w => w.Size);
        foreach (double cy in cys)
        {
            if (last - cy > 0.5 * size)
            {
                lines++;
            }

            last = cy;
        }

        return lines;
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

        // A reference number in the margin: [17].
        if (text.Length >= 3 && text[0] == '[' && text[^1] == ']')
        {
            return true;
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

    /// <summary>
    /// True when the cells of the column are whole numbers that count up (line numbers down the margin of a legal paper), unless the first row names the column.
    /// </summary>
    private static bool CountsUp(Grid g, int column, Dictionary<GridCell, string> texts)
    {
        var rows = new SortedDictionary<int, string>();
        foreach (GridCell c in g.Cells)
        {
            if (c.Col == column && c.ColSpan == 1 && c.Words.Count > 0 && !rows.ContainsKey(c.Row))
            {
                rows[c.Row] = texts[c].Trim();
            }
        }

        if (rows.Count < 4)
        {
            return false;
        }

        // The first row may be a title over the numbers: then it is text.
        int run = 0;
        int best = 0;
        long previous = long.MinValue;
        int numbers = 0;
        foreach (string t in rows.Values)
        {
            if (t.Length is > 0 and <= 4 && long.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long v))
            {
                numbers++;
                run = previous != long.MinValue && v == previous + 1 ? run + 1 : 1;
                previous = v;
                best = Math.Max(best, run);
            }
        }

        if (numbers < 0.8 * rows.Count || best < 0.6 * rows.Count || best < 4)
        {
            return false;
        }

        // Numbers beside lines of text; numbers beside numbers are a table with an index column.
        var counts = new List<double>();
        foreach (GridCell c in g.Cells)
        {
            if (c.Col != column && c.Words.Count > 0)
            {
                counts.Add(c.Words.Count);
            }
        }

        return Median(counts) >= 3.5;
    }

    /// <summary>
    /// Rules under rows or shaded bands inside the table: something besides the words that shows a table. A rule under a share of the rows, shading on a
    /// share of them, or rules that frame the body under a header (above the first row's text, under the first row and under the last) count; a lone rule
    /// above a page's columns of text does not.
    /// </summary>
    private bool HasSupport(Grid g)
    {
        if (_rulings is null || g.Rows < 2)
        {
            return false;
        }

        double width = g.R - g.L;
        bool Ruled(double lo, double hi)
        {
            foreach (Rule h in _rulings.Horizontal)
            {
                if (h.Pos >= lo && h.Pos <= hi && Math.Min(h.To, g.R + 3) - Math.Max(h.From, g.L - 3) >= 0.5 * width)
                {
                    return true;
                }
            }

            return false;
        }

        int gaps = 0;
        for (int r = 0; r + 1 < g.Rows; r++)
        {
            double a = Math.Min(g.RowB[r], g.RowT[r + 1]);
            double b = Math.Max(g.RowB[r], g.RowT[r + 1]);
            if (Ruled(a - 2, b + 2))
            {
                gaps++;
            }
        }

        if (gaps * 4 >= g.Rows - 1)
        {
            return true;
        }

        // Several rules across the table show rows that someone drew.
        int across = 0;
        foreach (Rule h in _rulings.Horizontal)
        {
            if (h.Pos >= g.B - 2 && h.Pos <= g.T + 2 && Math.Min(h.To, g.R + 3) - Math.Max(h.From, g.L - 3) >= 0.5 * width)
            {
                across++;
            }
        }

        if (across >= 3)
        {
            return true;
        }

        // A box around the whole of it, divided by rules between columns: cells that someone drew with their rows left open.
        double frame = Math.Max(12, 1.5 * (g.T - g.B) / g.Rows);
        if (Ruled(g.T - 3, g.T + frame) && Ruled(g.B - frame, g.B + 3))
        {
            double height = g.T - g.B;
            foreach (Rule v in _rulings.Vertical)
            {
                if (v.Pos > g.L + 4 && v.Pos < g.R - 4 && Math.Min(v.To, g.T + frame) - Math.Max(v.From, g.B - frame) >= 0.8 * height)
                {
                    return true;
                }
            }
        }

        // Rules above and below the whole body, with one under the header: the plain look of a printed table.
        double rowHeight = Math.Max(1, (g.T - g.B) / g.Rows);
        bool above = Ruled(g.T, g.T + 1.2 * rowHeight);
        bool below = Ruled(g.B - 1.2 * rowHeight, g.B);
        if (above && below && gaps >= 1)
        {
            return true;
        }

        int shaded = 0;
        for (int r = 0; r < g.Rows; r++)
        {
            if (RowShade(g, r) < 0.97)
            {
                shaded++;
            }
        }

        return shaded * 4 >= g.Rows;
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


        // The same for further columns of labels (a group name in the second column over several rows): a column of words that is filled in only some of its
        // rows, never in a column of figures, whose gaps sit under a filled cell and in rows that have text elsewhere.
        for (int k = 1; k < g.Cols; k++)
        {
            var filled = new List<GridCell>();
            for (int r = headerRows; r < g.Rows; r++)
            {
                if (at[r, k] is { Words.Count: > 0 } c && c.Row == r && c.ColSpan == 1 && !filled.Contains(c))
                {
                    filled.Add(c);
                }
            }

            // Groups begin at the first body row and each is longer than a row: a column of notes that happen to be set on some rows does not begin there.
            int body = g.Rows - headerRows;
            if (filled.Count < 2 || filled.Count > 0.5 * body || at[headerRows, k] is not { Words.Count: > 0 } || filled.Count(static c => c.Words.Any(static w => w.Text.Any(char.IsDigit))) > 0.2 * filled.Count)
            {
                continue;
            }

            for (int r = headerRows + 1; r < g.Rows; r++)
            {
                if (at[r, k] is not null)
                {
                    continue;
                }

                GridCell? above = at[r - 1, k];
                if (above is null || above.Words.Count == 0 || above.ColSpan != 1 || above.Row < headerRows)
                {
                    continue;
                }

                bool other = false;
                for (int m = 0; m < g.Cols; m++)
                {
                    if (m != k && at[r, m] is { Words.Count: > 0 })
                    {
                        other = true;
                        break;
                    }
                }

                if (other)
                {
                    above.RowSpan = r - above.Row + 1;
                    at[r, k] = above;
                }
            }
        }
    }
}
