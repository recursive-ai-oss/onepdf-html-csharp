namespace OnePdf.Html;

// Refusals for grids that line up like a table but are another kind of page content: a contents list, numbered definitions, the closing brackets
// of a court caption, equations set in parts, the strip over a journal's first page, a chart's key, text a drawing's lines happen to cross.
// Each rule needs several signs at once, so a real table that shares one of them stays a table.
internal sealed partial class TableDetector
{
    /// <summary>A leader is a run of this many dots (or ellipsis characters) that joins a title to its page number.</summary>
    private const int LeaderDots = 4;

    /// <summary>Marks of a plot (curves or slanted strokes) this far to each side of a small ruled grid, on both sides, make the grid a chart's key.</summary>
    private const double KeyReach = 60;

    /// <summary>The fewest marks on each side of a grid for it to sit inside a plot.</summary>
    private const int KeyMarks = 4;

    /// <summary>A strip within this share of the page height from its top or bottom edge is a running head or foot.</summary>
    private const double StripZone = 0.09;

    /// <summary>
    /// Whether an unruled grid is a list: a contents list or list of figures (titles led to their page numbers by dots, or by a column of section numbers
    /// and a column of page numbers), numbered definitions (a column of section numbers, then running text), or a court caption (a column of closing brackets).
    /// Rules or shading around the text say it is a table after all.
    /// </summary>
    private static bool LooksLikeListing(Grid g, Dictionary<GridCell, string> texts, bool support)
    {
        var columns = new List<GridCell>[g.Cols];
        for (int k = 0; k < g.Cols; k++)
        {
            columns[k] = [];
        }

        foreach (GridCell c in g.Cells)
        {
            if (c.Words.Count > 0 && c.ColSpan == 1 && texts[c].Trim().Length > 0)
            {
                columns[c.Col].Add(c);
            }
        }

        // A column of closing brackets or colons, one per line: the right-hand edge of the parties in a caption.
        for (int k = 0; k < g.Cols; k++)
        {
            int marks = columns[k].Count(c => IsBracketMark(texts[c].Trim()));
            if (marks >= 3 && marks >= 0.6 * columns[k].Count)
            {
                return true;
            }
        }

        if (support)
        {
            return false;
        }

        int first = IsRightToLeft(g) ? g.Cols - 1 : 0;
        int last = IsRightToLeft(g) ? 0 : g.Cols - 1;

        // Dot leaders in at least a third of the rows, and nothing like a table's several columns of numbers: a table of figures may lead its row labels with dots too.
        int leaders = g.Cells.Count(c => c.Words.Count > 0 && HasLeader(texts[c]));
        if (g.Cols <= 3 && leaders >= 2 && leaders >= g.Rows / 3.0)
        {
            bool figures = false;
            for (int k = 0; k < g.Cols; k++)
            {
                if (k != first && k != last && IsNumericColumn(columns[k], texts))
                {
                    figures = true;
                }
            }

            if (!figures)
            {
                return true;
            }
        }

        // Titles and the pages they begin on, with no dots between: every numeric column counts up in page-like steps (not 1, 2, 3 of a ranking), every other
        // column is text of several words, at most two pairs of columns (a contents list set in two columns).
        if (g.Cols <= 4 && g.Rows >= 8 && IsContentsByPages(g, columns, texts))
        {
            return true;
        }

        // Lines of "Label: value" (a listing's facts, an address block), each cell carrying its own label.
        int nonEmpty = columns.Sum(static c => c.Count);
        int labelled = columns.Sum(c => c.Count(x => IsLabelledValue(texts[x].Trim())));
        if (nonEmpty >= 4 && labelled >= 0.5 * nonEmpty)
        {
            return true;
        }

        // A column of section numbers (3.1, 4.2.1, Appendix VII) with running text or page numbers beside it, in at most three columns: no column of figures between.
        if (g.Cols <= 3 && columns[first].Count >= 3 && IsOutlineColumn(columns[first], texts) && BodyWords(columns, first, texts) >= 3)
        {
            bool figures = false;
            for (int k = 0; k < g.Cols; k++)
            {
                if (k != first && k != last && IsNumericColumn(columns[k], texts))
                {
                    figures = true;
                }
            }

            // A two-column list is the labels and their text; a column of numbers there is a table of values.
            if (g.Cols == 2 && IsNumericColumn(columns[last], texts))
            {
                figures = true;
            }

            if (!figures)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True for a cell of closing brackets only (one, or several for the lines it spans).</summary>
    private static bool IsBracketMark(string t) => t.Length is > 0 and <= 9 && t.All(static ch => ch is ')' or ']' or '}' or '\u00bb' or ' ');

    /// <summary>True when most cells are numbers, so the column is figures and not words.</summary>
    private static bool IsNumericColumn(List<GridCell> cells, Dictionary<GridCell, string> texts) =>
        cells.Count >= 3 && cells.Count(c => IsNumeric(texts[c].Trim())) >= 0.6 * cells.Count;

    private static bool HasLeader(string text)
    {
        int run = 0;
        foreach (char ch in text)
        {
            if (ch is '.' or '\u2026' or '\u00b7')
            {
                run += ch == '\u2026' ? 3 : 1;
                if (run >= LeaderDots)
                {
                    return true;
                }
            }
            else if (ch != ' ')
            {
                run = 0;
            }
        }

        return false;
    }

    /// <summary>"Price: $219,900.00", "Category: for sale": a short label, a colon, a space and a value.</summary>
    private static bool IsLabelledValue(string t)
    {
        int colon = t.IndexOf(':', StringComparison.Ordinal);
        if (colon is < 3 or > 30 || colon + 2 >= t.Length || t[colon + 1] != ' ' || !char.IsLetter(t[0]))
        {
            return false;
        }

        // The label is words, not a ratio or a time ("1 : 2", "10:30 start").
        ReadOnlySpan<char> label = t.AsSpan(0, colon);
        return label.Count(' ') <= 3 && !label.ContainsAnyInRange('0', '9');
    }

    private static bool IsContentsByPages(Grid g, List<GridCell>[] columns, Dictionary<GridCell, string> texts)
    {
        int pageColumns = 0;
        for (int k = 0; k < g.Cols; k++)
        {
            List<GridCell> cells = columns[k];
            if (cells.Count < 5)
            {
                return false;
            }

            var values = new List<int>();
            foreach (GridCell c in cells)
            {
                string t = texts[c].Trim();
                if (t.Length is > 0 and <= 4 && t.All(static ch => char.IsAsciiDigit(ch)))
                {
                    values.Add(int.Parse(t, System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            if (values.Count >= 0.8 * cells.Count)
            {
                // Page numbers: mostly going up (a list of tables and then one of figures starts over), and not by one every time.
                int up = 0;
                int jumps = 0;
                int back = 0;
                for (int i = 1; i < values.Count; i++)
                {
                    if (values[i] > values[i - 1])
                    {
                        up++;
                        if (values[i] - values[i - 1] > 1)
                        {
                            jumps++;
                        }
                    }
                    else if (values[i] < values[i - 1])
                    {
                        back++;
                    }
                }

                if (back > 0.25 * (values.Count - 1) || up < 0.6 * (values.Count - 1) || jumps < 0.3 * (values.Count - 1))
                {
                    return false;
                }

                pageColumns++;
            }
            else if (BodyWordsOf(cells) < 4)
            {
                return false;
            }
        }

        return pageColumns >= 1 && pageColumns <= 2;
    }

    private static double BodyWordsOf(List<GridCell> cells) => Median([.. cells.Select(static c => (double)c.Words.Count)]);

    /// <summary>The median number of words in the cells outside the label column.</summary>
    private static double BodyWords(List<GridCell>[] columns, int labels, Dictionary<GridCell, string> texts)
    {
        var counts = new List<double>();
        for (int k = 0; k < columns.Length; k++)
        {
            if (k == labels)
            {
                continue;
            }

            foreach (GridCell c in columns[k])
            {
                if (!IsNumeric(texts[c].Trim()))
                {
                    counts.Add(c.Words.Count);
                }
            }
        }

        return Median(counts);
    }

    /// <summary>
    /// True when the column holds the labels of an outline, one to an entry, that follow each other: 3.1, 3.2, 3.2.1, 3.3 (or Appendix VII, Chapter 4, Table 2).
    /// Numbers that merely have a point in them (wavelengths, prices) do not step like that.
    /// </summary>
    private static bool IsOutlineColumn(List<GridCell> cells, Dictionary<GridCell, string> texts)
    {
        int named = 0;
        var numbers = new List<int[]>();
        foreach (GridCell c in cells)
        {
            string t = texts[c].Trim();
            if (IsNamedLabel(t))
            {
                named++;
            }
            else if (ParseOutlineNumber(t) is int[] n)
            {
                numbers.Add(n);
            }
        }

        if (named >= 0.7 * cells.Count)
        {
            return true;
        }

        if (numbers.Count < 0.7 * cells.Count || numbers.Count < 3)
        {
            return false;
        }

        int steps = 0;
        for (int i = 1; i < numbers.Count; i++)
        {
            if (IsOutlineStep(numbers[i - 1], numbers[i]))
            {
                steps++;
            }
        }

        return steps >= 0.6 * (numbers.Count - 1);
    }

    /// <summary>The next label of an outline after <paramref name="p"/>: the same level one on, a first child, or a later sibling of an ancestor.</summary>
    private static bool IsOutlineStep(int[] p, int[] n)
    {
        if (n.Length == p.Length + 1)
        {
            return n[^1] == 1 && n.AsSpan(0, p.Length).SequenceEqual(p);
        }

        if (n.Length > p.Length || n.Length == 0)
        {
            return false;
        }

        for (int k = 0; k < n.Length - 1; k++)
        {
            if (n[k] != p[k])
            {
                return false;
            }
        }

        return n[^1] == p[n.Length - 1] + 1;
    }

    private static bool IsNamedLabel(string t)
    {
        foreach (string word in new[] { "Appendix ", "Chapter ", "Section ", "Part ", "Article ", "Figure ", "Table ", "Annex " })
        {
            if (t.Length <= 14 && t.StartsWith(word, StringComparison.OrdinalIgnoreCase) && t.Length > word.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>"3.1", "4.2.1", "A.3" (the letter counts as the first number): the label of a section. Null for anything else, and for one number with no point.</summary>
    private static int[]? ParseOutlineNumber(string t)
    {
        if (t.Length == 0 || t.Length > 14)
        {
            return null;
        }

        var parts = new List<int>();
        int i = 0;
        if (char.IsAsciiLetterUpper(t[0]))
        {
            if (t.Length < 3 || t[1] is not ('.' or '-'))
            {
                return null;
            }

            parts.Add(t[0] - 'A' + 1);
            i = 2;
        }

        while (i < t.Length)
        {
            int start = i;
            int value = 0;
            while (i < t.Length && char.IsAsciiDigit(t[i]) && i - start < 3)
            {
                value = (value * 10) + (t[i] - '0');
                i++;
            }

            if (i == start)
            {
                return null;
            }

            parts.Add(value);
            if (i < t.Length)
            {
                if (t[i] != '.')
                {
                    return null;
                }

                i++;
            }
        }

        return parts.Count >= 2 ? [.. parts] : null;
    }

    /// <summary>
    /// True for equations set in parts: most cells are fragments of mathematics (operators, brackets, lone letters or Greek letters), and few hold a word.
    /// A table about mathematics has words in its header and body.
    /// </summary>
    private static bool LooksLikeEquations(Grid g, Dictionary<GridCell, string> texts)
    {
        int filled = 0;
        int math = 0;
        int wordy = 0;
        int figures = 0;
        foreach (GridCell c in g.Cells)
        {
            string t = texts[c].Trim();
            if (c.Words.Count == 0 || t.Length == 0)
            {
                continue;
            }

            filled++;
            if (IsNumeric(t))
            {
                figures++;
            }

            if (IsMathFragment(t, c))
            {
                math++;
            }

            if (HasWordOfLetters(t, 4))
            {
                wordy++;
            }
        }

        return filled >= 6 && math >= 0.4 * filled && wordy <= 0.35 * filled && figures <= 0.3 * filled;
    }

    private static bool IsMathFragment(string t, GridCell cell)
    {
        if (IsNumeric(t))
        {
            return false;
        }

        foreach (char ch in t)
        {
            // A symbol the font cannot name comes out as the replacement character or a private-use code: in a cell, a piece of a formula set in a symbol font.
            // (Measured values with a few unnamed symbols in them, such as a number and its uncertainty, are data and stay out.)
            if ((ch == '\uFFFD' || ch is >= '\uE000' and <= '\uF8FF') && !HasDigitRun(t, 3))
            {
                return true;
            }

            if (ch is '=' or '\u2211' or '\u222b' or '\u221a' or '\u2202' or '\u2207' or '\u2208' or '\u2209'
                or '\u2282' or '\u2283' or '\u2200' or '\u2203' or '\u221e' or '\u2192' or '\u2190')
            {
                return true;
            }
        }

        // One letter (a variable) or one Greek letter, a bracket, a comma or a sign: a piece of a formula that stands in a cell of its own.
        if (t.Length == 1)
        {
            return (char.IsLetter(t[0]) && (t[0] > '\u007f' || cell.Words.All(static w => w.Source.IsItalic))) || t[0] is '(' or ')' or '[' or ']' or '{' or '}' or ',' or '/' or '^' or '\u2212';
        }

        return t.Length <= 3 && t.All(static ch => ch is '(' or ')' or '[' or ']' or '{' or '}' or ',' or '/' or '^' or ' ' or '\u2212');
    }

    private static bool HasDigitRun(string t, int length)
    {
        int run = 0;
        foreach (char ch in t)
        {
            run = char.IsAsciiDigit(ch) ? run + 1 : 0;
            if (run >= length)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasWordOfLetters(string t, int length)
    {
        int run = 0;
        foreach (char ch in t)
        {
            run = char.IsLetter(ch) ? run + 1 : 0;
            if (run >= length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A header and one row in the top or bottom edge of a page, of cells that are not figures: the strip a journal prints over its first page (title, volume,
    /// issue, dates), or a footer set in columns. A table that begins or ends there carries figures in its body.
    /// </summary>
    private bool LooksLikeRunningStrip(Grid g, Dictionary<GridCell, string> texts, int headerRows, bool support)
    {
        bool atEdge = g.B >= _pageH * (1 - StripZone) || g.T <= _pageH * StripZone;
        if (support || !atEdge || g.Rows > 3 || g.Cols < 3 || headerRows < 1)
        {
            return false;
        }

        int body = 0;
        int numeric = 0;
        foreach (GridCell c in g.Cells)
        {
            if (c.Row >= headerRows && c.Words.Count > 0 && texts[c].Trim().Length > 0)
            {
                body++;
                if (IsNumeric(texts[c].Trim()))
                {
                    numeric++;
                }
            }
        }

        return numeric < 0.5 * body;
    }

    /// <summary>
    /// True for a small ruled grid with the strokes of a plot on both sides of it: the key of a chart (a swatch and a name in each box), not a table. Data
    /// curves run up to it from the left and continue on the right.
    /// </summary>
    private bool LooksLikeKey(Grid g)
    {
        if (_rulings is null || g.Rows > 4)
        {
            return false;
        }

        int left = 0;
        int right = 0;
        foreach (PdfRectangle a in _rulings.Art)
        {
            double cx = (a.Left + a.Right) / 2;
            double cy = (a.Bottom + a.Top) / 2;
            if (cy < g.B - 10 || cy > g.T + 10)
            {
                continue;
            }

            if (cx < g.L && cx >= g.L - KeyReach)
            {
                left++;
            }
            else if (cx > g.R && cx <= g.R + KeyReach)
            {
                right++;
            }
        }

        return left >= KeyMarks && right >= KeyMarks;
    }

    /// <summary>
    /// True when the words of a ruled grid run across its edges: lines of text that a drawing's lines happen to cut into cells. In a table every word lies
    /// inside its cell.
    /// </summary>
    private static bool TextCrossesGrid(Grid g)
    {
        int words = 0;
        int crossing = 0;
        foreach (GridCell c in g.Cells)
        {
            foreach (TableWord w in c.Words)
            {
                words++;
                double width = Math.Max(w.R - w.L, 0.1);
                double height = Math.Max(w.T - w.B, 0.1);
                double outX = Math.Max(0, g.L - w.L) + Math.Max(0, w.R - g.R);
                double outY = Math.Max(0, g.B - w.B) + Math.Max(0, w.T - g.T);
                if (outX > 0.4 * width || outY > 0.4 * height)
                {
                    crossing++;
                }
            }
        }

        return crossing >= 3 && crossing >= 0.1 * words;
    }
}
