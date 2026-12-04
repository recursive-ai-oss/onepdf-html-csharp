namespace OnePdf.Html;

/// <summary>One cell of a detected table: where it sits in the grid, what it spans and the words in it.</summary>
public sealed class PdfHtmlTableCell
{
    internal PdfHtmlTableCell(int row, int column, int rowSpan, int columnSpan, PdfRectangle bounds, bool isHeader, string text, IReadOnlyList<PdfHtmlTextWord> words)
    {
        Row = row;
        Column = column;
        RowSpan = rowSpan;
        ColumnSpan = columnSpan;
        Bounds = bounds;
        IsHeader = isHeader;
        Text = text;
        Words = words;
    }

    /// <summary>The zero-based row of the cell's top edge.</summary>
    public int Row { get; }

    /// <summary>The zero-based column of the cell's first column, counted in reading direction (from the right in a right-to-left table).</summary>
    public int Column { get; }

    /// <summary>How many rows the cell covers (at least 1).</summary>
    public int RowSpan { get; }

    /// <summary>How many columns the cell covers (at least 1).</summary>
    public int ColumnSpan { get; }

    /// <summary>The area of the cell in upright page space (points, y up). For an empty cell, the area its grid position covers.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>True for a header cell: part of a header row or of a header column.</summary>
    public bool IsHeader { get; }

    /// <summary>The cell's text: its lines joined with a space, words in logical order. Empty for an empty cell.</summary>
    public string Text { get; }

    /// <summary>The words of the cell in reading order. Empty for an empty cell.</summary>
    public IReadOnlyList<PdfHtmlTextWord> Words { get; }
}

/// <summary>
/// A table found on one page, from the page's rulings and the positions of its words. Cells are listed row by row, left to right in reading direction;
/// a cell covered by a span of another cell is not listed again. Every position of the grid is covered by exactly one cell, empty ones included.
/// </summary>
/// <remarks>
/// Rules in short (the thresholds are in <c>TableDetector</c>): ruled tables come from rulings that form a grid of at least two rows and two columns, spans
/// from the missing edges; unruled tables from consecutive baselines whose words fall into the same columns, with column gaps that stay open down the
/// rows; a header comes from bold type, a rule or shading under the first rows, or from text above columns of numbers. Layouts that look like tables but
/// are not (label and value lines, contents lists, bulleted lists, two columns of prose) are rejected.
/// </remarks>
public sealed class PdfHtmlTable
{
    internal PdfHtmlTable(PdfRectangle bounds, int rowCount, int columnCount, IReadOnlyList<PdfHtmlTableCell> cells, int headerRowCount, int headerColumnCount,
        bool isRuled, bool isRightToLeft, IReadOnlyList<(double Left, double Right)> columns, bool atPageTop, bool atPageBottom, int turn = 0)
    {
        Turn = turn;
        Bounds = bounds;
        RowCount = rowCount;
        ColumnCount = columnCount;
        Cells = cells;
        HeaderRowCount = headerRowCount;
        HeaderColumnCount = headerColumnCount;
        var columnsOfLabels = new SortedSet<int>();
        foreach (PdfHtmlTableCell c in cells)
        {
            if (c.IsHeader && c.Row >= headerRowCount)
            {
                columnsOfLabels.Add(c.Column);
            }
        }

        HeaderColumns = [.. columnsOfLabels];
        IsRuled = isRuled;
        IsRightToLeft = isRightToLeft;
        Columns = columns;
        AtPageTop = atPageTop;
        AtPageBottom = atPageBottom;
    }

    /// <summary>The area of the table in upright page space (points, y up).</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>
    /// The quarter turns of the direction the table's text runs in on the page (see <c>PdfHtmlTextWord.Turn</c>): 0 for an upright table. <see cref="Columns"/>,
    /// <see cref="AtPageTop"/> and <see cref="AtPageBottom"/> are in the frame turned to read the table; the cell and table bounds are in page space.
    /// </summary>
    internal int Turn { get; }

    /// <summary>The number of rows, header rows included.</summary>
    public int RowCount { get; }

    /// <summary>The number of columns.</summary>
    public int ColumnCount { get; }

    /// <summary>The cells in row-major order.</summary>
    public IReadOnlyList<PdfHtmlTableCell> Cells { get; }

    /// <summary>How many rows from the top are header rows (0 when none was recognised).</summary>
    public int HeaderRowCount { get; }

    /// <summary>How many columns from the start are header columns for the body rows (0 or 1). <see cref="HeaderColumns"/> lists every header column, leading or not.</summary>
    public int HeaderColumnCount { get; }

    /// <summary>
    /// The columns, counted as <see cref="PdfHtmlTableCell.Column"/> is, whose cells below the header rows are header cells: the leading column of row labels and,
    /// in a table of label and value pairs, the further columns of labels. Empty when the body has no header cells.
    /// </summary>
    public IReadOnlyList<int> HeaderColumns { get; }

    /// <summary>True when the grid comes from ruling lines, false when from the alignment of words.</summary>
    public bool IsRuled { get; }

    /// <summary>True when the table reads from right to left; column 0 is then the rightmost.</summary>
    public bool IsRightToLeft { get; }

    /// <summary>The horizontal extent of each column in reading order (left, right), used to recognise the same table on the next page.</summary>
    public IReadOnlyList<(double Left, double Right)> Columns { get; }

    /// <summary>True when nothing but running heads stands above the table: it may continue a table of the previous page.</summary>
    public bool AtPageTop { get; }

    /// <summary>True when nothing but running feet stands below the table: it may go on on the next page.</summary>
    public bool AtPageBottom { get; }
}

/// <summary>Tables recognised on a page and the helpers that place them among the page's text blocks and join them across page breaks.</summary>
public static class PdfHtmlTables
{
    /// <summary>
    /// Decides whether <paramref name="next"/>, at the top of a page, continues <paramref name="previous"/>, at the bottom of the page before: the same
    /// number of columns at the same positions, and neither is cut off from the page edge by text of its own page. When it does, the number of rows
    /// at the top of <paramref name="next"/> that repeat the header of <paramref name="previous"/> is given in <paramref name="repeatedHeaderRows"/>.
    /// </summary>
    /// <param name="previous">The last table of the earlier page.</param>
    /// <param name="next">The first table of the later page.</param>
    /// <param name="repeatedHeaderRows">The rows at the top of <paramref name="next"/> that repeat the previous table's header.</param>
    /// <returns>True when the two are one table.</returns>
    public static bool Continues(PdfHtmlTable previous, PdfHtmlTable next, out int repeatedHeaderRows)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        repeatedHeaderRows = 0;
        if (!previous.AtPageBottom || !next.AtPageTop || previous.ColumnCount != next.ColumnCount || previous.IsRightToLeft != next.IsRightToLeft || previous.Turn != next.Turn)
        {
            return false;
        }

        // Every column must sit where it sat before. Page margins may differ a little between pages, so the table is compared by its own columns.
        const double tolerance = 4;
        int match = 0;
        for (int i = 0; i < previous.Columns.Count; i++)
        {
            (double l0, double r0) = previous.Columns[i];
            (double l1, double r1) = next.Columns[i];
            if (Math.Abs(l0 - l1) <= tolerance || Math.Abs(r0 - r1) <= tolerance || (l1 < r0 && l0 < r1 && Math.Abs(((l0 + r0) / 2) - ((l1 + r1) / 2)) <= tolerance))
            {
                match++;
            }
        }

        if (match < Math.Max(2, previous.Columns.Count - (previous.Columns.Count / 4)))
        {
            return false;
        }

        // The header repeats when the first rows of the later table read as the header rows of the earlier one.
        // An earlier part whose header was not recognised takes the header the later part found, when its first rows read the same.
        int h = previous.HeaderRowCount > 0 ? previous.HeaderRowCount : next.HeaderRowCount;
        if (h > 0 && next.RowCount > h && previous.RowCount > h)
        {
            string[] a = RowTexts(previous, h);
            string[] b = RowTexts(next, h);
            bool same = true;
            for (int i = 0; i < h; i++)
            {
                if (a[i] != b[i])
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                repeatedHeaderRows = h;
            }
        }

        return true;
    }

    /// <summary>
    /// A single line at the top of a page, read as one row that goes on <paramref name="previous"/>, the table the page before ends with. A page with one row
    /// of a table has no table of its own to be recognised in (a grid needs two rows), so the row is found from the columns of the table above: every word
    /// must stand in one column, at least two columns must hold words, the words of neighbouring columns must be a cell gap apart, and the result must be
    /// accepted by <see cref="Continues"/>, which compares the cells' positions with the columns. Text that merely lies across the columns is no row.
    /// </summary>
    /// <param name="previous">The last table of the earlier page.</param>
    /// <param name="words">The words of the line, in reading order, in page space.</param>
    /// <param name="atPageBottom">Nothing but running feet stands below the line, so the table may go on on the next page.</param>
    /// <returns>A one-row table at the top of its page, or null when the line is not a row of <paramref name="previous"/>.</returns>
    internal static PdfHtmlTable? LoneRow(PdfHtmlTable previous, IReadOnlyList<PdfHtmlTextWord> words, bool atPageBottom)
    {
        // The columns of a right-to-left table and of a turned one are in another frame; their rows are left to the table finder.
        if (words.Count < 2 || !previous.AtPageBottom || previous.IsRightToLeft || previous.Turn != 0 || previous.ColumnCount < 2 || previous.Columns.Count != previous.ColumnCount)
        {
            return null;
        }

        int columns = previous.ColumnCount;
        var cellWords = new List<PdfHtmlTextWord>?[columns];
        double size = 0;
        foreach (PdfHtmlTextWord w in words)
        {
            double cx = (w.Bounds.Left + w.Bounds.Right) / 2;
            int at = -1;
            for (int i = 0; i < columns; i++)
            {
                if (cx >= previous.Columns[i].Left - 1 && cx <= previous.Columns[i].Right + 1)
                {
                    if (at >= 0)
                    {
                        return null;
                    }

                    at = i;
                }
            }

            if (at < 0)
            {
                return null;
            }

            (cellWords[at] ??= []).Add(w);
            size = Math.Max(size, w.FontSize);
        }

        int filled = 0;
        double lastRight = double.NegativeInfinity;
        for (int i = 0; i < columns; i++)
        {
            if (cellWords[i] is not { Count: > 0 } list)
            {
                continue;
            }

            filled++;
            // Two cells are a cell gap apart; words of one phrase that happen to stand in two columns are not two cells.
            if (lastRight > double.NegativeInfinity && list.Min(static w => w.Bounds.Left) - lastRight < 0.75 * size)
            {
                return null;
            }

            lastRight = list.Max(static w => w.Bounds.Right);
        }

        if (filled < 2 || filled * 2 < columns)
        {
            return null;
        }

        var cells = new List<PdfHtmlTableCell>(columns);
        var extents = new (double Left, double Right)[columns];
        double bottom = words.Min(static w => w.Bounds.Bottom);
        double top = words.Max(static w => w.Bounds.Top);
        for (int i = 0; i < columns; i++)
        {
            List<PdfHtmlTextWord>? list = cellWords[i];
            // A ruled grid's cells are the boxes of the grid, whatever the text inside them does; the words only tell which boxes are filled.
            bool own = list is { Count: > 0 } && !previous.IsRuled;
            double l = own ? list!.Min(static w => w.Bounds.Left) : previous.Columns[i].Left;
            double r = own ? list!.Max(static w => w.Bounds.Right) : previous.Columns[i].Right;
            extents[i] = (l, r);
            cells.Add(new PdfHtmlTableCell(0, i, 1, 1, new PdfRectangle(l, bottom, r, top), false, list is null ? string.Empty : string.Join(' ', list.Select(static w => w.Text)), list ?? []));
        }

        // Empty columns keep the earlier table's extent, so that only the columns with words are compared with it.
        var row = new PdfHtmlTable(new PdfRectangle(extents.Min(static e => e.Left), bottom, extents.Max(static e => e.Right), top), 1, columns, cells, 0, 0, previous.IsRuled, false, extents, true, atPageBottom);
        return Continues(previous, row, out _) ? row : null;
    }

    /// <summary>
    /// The row of <paramref name="next"/> that goes on the last row of <paramref name="previous"/>, or -1. A row cut by a page break leaves a first row on the
    /// next page whose first column is empty and whose other text sits under cells of the last row that already have text. Rows that span rows are left alone.
    /// </summary>
    internal static int ContinuationRow(PdfHtmlTable previous, PdfHtmlTable next, int repeatedHeaderRows)
    {
        int row = repeatedHeaderRows;
        int last = previous.RowCount - 1;
        if (row >= next.RowCount || last < previous.HeaderRowCount)
        {
            return -1;
        }

        int texts = 0;
        foreach (PdfHtmlTableCell c in next.Cells)
        {
            if (c.Row != row)
            {
                continue;
            }

            if (c.RowSpan > 1 || c.ColumnSpan > 1)
            {
                return -1;
            }

            if (c.Text.Length == 0)
            {
                continue;
            }

            if (c.Column == 0 || c.IsHeader && row < next.HeaderRowCount)
            {
                return -1;
            }

            bool under = false;
            foreach (PdfHtmlTableCell p in previous.Cells)
            {
                if (p.Row == last && p.Column == c.Column && p.ColumnSpan == 1 && p.Text.Length > 0)
                {
                    under = true;
                    break;
                }
            }

            if (!under)
            {
                return -1;
            }

            texts++;
        }

        return texts > 0 ? row : -1;
    }

    /// <summary>
    /// One table from two parts that <see cref="Continues"/> accepted: the rows of <paramref name="next"/> follow those of <paramref name="previous"/>, without
    /// its first <paramref name="repeatedHeaderRows"/> rows. When the header was not repeated, rows of <paramref name="next"/> that were taken for header rows are
    /// body rows. The result may be merged again with the part after it. Bounds, columns and edge flags are those of <paramref name="previous"/>, except
    /// <see cref="PdfHtmlTable.AtPageBottom"/>, which comes from <paramref name="next"/>. A cell that spans rows across the page break is not extended.
    /// </summary>
    /// <param name="previous">The earlier part.</param>
    /// <param name="next">The later part.</param>
    /// <param name="repeatedHeaderRows">As returned by <see cref="Continues"/>.</param>
    /// <returns>The joined table.</returns>
    public static PdfHtmlTable Merge(PdfHtmlTable previous, PdfHtmlTable next, int repeatedHeaderRows)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfNegative(repeatedHeaderRows);
        int cont = ContinuationRow(previous, next, repeatedHeaderRows);
        int shift = previous.RowCount - repeatedHeaderRows - (cont >= 0 ? 1 : 0);
        int headerRows = previous.HeaderRowCount > 0 ? previous.HeaderRowCount : repeatedHeaderRows;
        var cells = new List<PdfHtmlTableCell>(previous.Cells.Count + next.Cells.Count);
        if (cont >= 0)
        {
            // The first row of the later part goes on where the last row of the earlier part stopped: its text joins that row's cells.
            var extra = new Dictionary<int, PdfHtmlTableCell>();
            foreach (PdfHtmlTableCell c in next.Cells)
            {
                if (c.Row == cont && c.Text.Length > 0)
                {
                    extra[c.Column] = c;
                }
            }

            foreach (PdfHtmlTableCell c in previous.Cells)
            {
                if (c.Row == previous.RowCount - 1 && extra.TryGetValue(c.Column, out PdfHtmlTableCell? more))
                {
                    var words = new List<PdfHtmlTextWord>(c.Words.Count + more.Words.Count);
                    words.AddRange(c.Words);
                    words.AddRange(more.Words);
                    cells.Add(new PdfHtmlTableCell(c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.Bounds, c.IsHeader, c.Text + " " + more.Text, words));
                }
                else
                {
                    cells.Add(c);
                }
            }
        }
        else
        {
            cells.AddRange(previous.Cells);
        }

        if (headerRows > previous.HeaderRowCount)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                PdfHtmlTableCell c = cells[i];
                if (c.Row < headerRows && !c.IsHeader)
                {
                    cells[i] = new PdfHtmlTableCell(c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.Bounds, true, c.Text, c.Words);
                }
            }
        }

        foreach (PdfHtmlTableCell c in next.Cells)
        {
            if (c.Row < repeatedHeaderRows || c.Row == cont)
            {
                continue;
            }

            // Rows the later page took for a header, which the earlier page did not repeat, are data; a header column stays one.
            bool header = c.IsHeader && (c.Row >= next.HeaderRowCount) && next.HeaderColumns.Contains(c.Column);
            cells.Add(new PdfHtmlTableCell(c.Row + shift, c.Column, Math.Min(c.RowSpan, next.RowCount - c.Row), c.ColumnSpan, c.Bounds, header, c.Text, c.Words));
        }

        return new PdfHtmlTable(previous.Bounds, shift + next.RowCount, previous.ColumnCount, cells, headerRows, previous.HeaderColumnCount, previous.IsRuled, previous.IsRightToLeft, previous.Columns, previous.AtPageTop, next.AtPageBottom, previous.Turn);
    }

    /// <summary>
    /// The page's blocks and tables in reading order. A table stands where its first covered block would stand; words a table covers are removed from the
    /// blocks they were in, and blocks left empty are dropped. Blocks that no table touches are returned as they are.
    /// </summary>
    /// <param name="text">The page's text.</param>
    /// <param name="tables">The tables of the page.</param>
    /// <returns>Each item is a <see cref="PdfHtmlTextBlock"/> or a <see cref="PdfHtmlTable"/>.</returns>
    public static IReadOnlyList<object> Flow(PdfHtmlPageText text, IReadOnlyList<PdfHtmlTable> tables)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(tables);
        var items = new List<object>(text.Blocks.Count + tables.Count);
        if (tables.Count == 0)
        {
            items.AddRange(text.Blocks);
            return items;
        }

        var placed = new bool[tables.Count];
        foreach (PdfHtmlTextBlock block in text.Blocks)
        {
            var kept = new List<PdfHtmlTextLine>(block.Lines.Count);
            bool changed = false;
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                var words = new List<PdfHtmlTextWord>(line.Words.Count);
                var firsts = new List<int>();
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    int t = Covering(tables, w.Bounds);
                    if (t < 0)
                    {
                        words.Add(w);
                        continue;
                    }

                    changed = true;
                    if (!placed[t])
                    {
                        placed[t] = true;
                        firsts.Add(t);
                    }
                }

                if (firsts.Count > 0)
                {
                    // The table stands before the text that follows it: what this block kept so far comes first.
                    if (kept.Count > 0)
                    {
                        items.Add(Partial(block, kept));
                        kept = [];
                    }

                    foreach (int t in firsts)
                    {
                        items.Add(tables[t]);
                    }
                }

                if (words.Count == line.Words.Count)
                {
                    kept.Add(line);
                }
                else if (words.Count > 0)
                {
                    kept.Add(Rebuild(line, words));
                }
            }

            if (!changed)
            {
                items.Add(block);
            }
            else if (kept.Count > 0)
            {
                items.Add(Partial(block, kept));
            }
        }

        for (int i = 0; i < tables.Count; i++)
        {
            if (!placed[i])
            {
                items.Add(tables[i]);
            }
        }

        return items;
    }

    private static int Covering(IReadOnlyList<PdfHtmlTable> tables, PdfRectangle word)
    {
        double cx = (word.Left + word.Right) / 2;
        double cy = (word.Bottom + word.Top) / 2;
        for (int i = 0; i < tables.Count; i++)
        {
            PdfRectangle r = tables[i].Bounds;
            if (cx >= r.Left - 0.5 && cx <= r.Right + 0.5 && cy >= r.Bottom - 0.5 && cy <= r.Top + 0.5)
            {
                return i;
            }
        }

        return -1;
    }

    private static PdfHtmlTextLine Rebuild(PdfHtmlTextLine line, List<PdfHtmlTextWord> words)
    {
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (PdfHtmlTextWord w in words)
        {
            l = Math.Min(l, w.Bounds.Left);
            b = Math.Min(b, w.Bounds.Bottom);
            r = Math.Max(r, w.Bounds.Right);
            t = Math.Max(t, w.Bounds.Top);
        }

        return new PdfHtmlTextLine(words, new PdfRectangle(l, b, r, t), line.Direction, line.IsVertical);
    }

    private static PdfHtmlTextBlock Partial(PdfHtmlTextBlock block, List<PdfHtmlTextLine> lines)
    {
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (PdfHtmlTextLine line in lines)
        {
            l = Math.Min(l, line.Bounds.Left);
            b = Math.Min(b, line.Bounds.Bottom);
            r = Math.Max(r, line.Bounds.Right);
            t = Math.Max(t, line.Bounds.Top);
        }

        return new PdfHtmlTextBlock([.. lines], new PdfRectangle(l, b, r, t), block.Role, false);
    }

    private static string[] RowTexts(PdfHtmlTable table, int rows)
    {
        var texts = new string[rows];
        for (int i = 0; i < rows; i++)
        {
            texts[i] = string.Join('\u001f', table.Cells.Where(c => c.Row == i).Select(c => Normalize(c.Text)));
        }

        return texts;
    }

    private static string Normalize(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
