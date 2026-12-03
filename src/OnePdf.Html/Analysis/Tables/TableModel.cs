namespace OnePdf.Html;

/// <summary>A word as the table finder sees it: its box in the frame the table is searched in, the logical position it had in the page's text, and the facts about its type that headers are judged by.</summary>
internal sealed class TableWord
{
    internal TableWord(PdfHtmlTextWord source, PdfRectangle bounds, int seq, int lineId, bool rtl, bool bold, bool running)
    {
        Source = source;
        Text = source.Text;
        L = bounds.Left;
        B = bounds.Bottom;
        R = bounds.Right;
        T = bounds.Top;
        Size = source.FontSize;
        Seq = seq;
        LineId = lineId;
        Rtl = rtl;
        Bold = bold;
        Running = running;
    }

    internal PdfHtmlTextWord Source { get; }

    internal string Text { get; }

    internal double L { get; }

    internal double B { get; }

    internal double R { get; }

    internal double T { get; }

    internal double Size { get; }

    /// <summary>Position among all words of the page in reading order.</summary>
    internal int Seq { get; }

    /// <summary>Which line of the page's text the word came from; words of one line keep their logical order.</summary>
    internal int LineId { get; }

    internal bool Rtl { get; }

    internal bool Bold { get; set; }

    /// <summary>True for text a page repeats in its head or foot (running heads, page numbers).</summary>
    internal bool Running { get; }

    /// <summary>True for a word of a block of running text, which does not take part in tables that nothing draws.</summary>
    internal bool Prose { get; init; }

    internal double Cx => (L + R) / 2;

    internal double Cy => (B + T) / 2;

    internal double Height => Math.Max(T - B, 0.1);
}

/// <summary>Words of one baseline, left to right, split where the gaps are wide enough to separate cells.</summary>
internal sealed class TableRow
{
    internal TableRow(double cy, double size)
    {
        Cy = cy;
        Size = size;
    }

    internal double Cy { get; set; }

    internal double Size { get; set; }

    internal double Bottom { get; set; } = double.MaxValue;

    internal double Top { get; set; } = double.MinValue;

    internal List<TableWord> Words { get; } = [];

    internal List<TableSeg> Segs { get; set; } = [];
}

/// <summary>A run of words on one baseline with no cell-sized gap inside: the candidate for one cell (or part of one).</summary>
internal sealed class TableSeg
{
    internal List<TableWord> Words { get; } = [];

    internal double L { get; set; } = double.MaxValue;

    internal double R { get; set; } = double.MinValue;

    internal double Width => R - L;

    internal void Add(TableWord w)
    {
        Words.Add(w);
        L = Math.Min(L, w.L);
        R = Math.Max(R, w.R);
    }
}

/// <summary>A cell while the grid is being built; <see cref="Words"/> are the words in it, in no order yet.</summary>
internal sealed class GridCell
{
    internal int Row { get; set; }

    internal int Col { get; set; }

    internal int RowSpan { get; set; } = 1;

    internal int ColSpan { get; set; } = 1;

    internal bool Header { get; set; }

    internal List<TableWord> Words { get; } = [];
}

/// <summary>A table before its header is decided: rows, columns, cells and the extents of each row and column in page space.</summary>
internal sealed class Grid
{
    internal int Rows { get; set; }

    internal int Cols { get; set; }

    internal bool Ruled { get; set; }

    /// <summary>True for a table whose structure a text source gave (recognised text); its cells and spans are taken as they are.</summary>
    internal bool Recognised { get; set; }

    /// <summary>Rows at the top that are known to be header rows (a header drawn in a box, joined with a body that is not).</summary>
    internal int HeaderHint { get; set; }

    internal List<GridCell> Cells { get; } = [];

    /// <summary>Left and right edge of each column, in page space, left to right (not mirrored).</summary>
    internal double[] ColL { get; set; } = [];

    internal double[] ColR { get; set; } = [];

    /// <summary>Top and bottom edge of each row, top to bottom.</summary>
    internal double[] RowT { get; set; } = [];

    internal double[] RowB { get; set; } = [];

    internal double L { get; set; }

    internal double B { get; set; }

    internal double R { get; set; }

    internal double T { get; set; }
}
