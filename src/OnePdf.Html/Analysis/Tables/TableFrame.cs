namespace OnePdf.Html;

/// <summary>
/// The frame a page's tables are searched in. Text that runs sideways on the displayed page is read with the head turned, so its table is found in a
/// frame turned the same way: the text runs left to right and the next line comes below, whatever the page's own axes are. Rows and columns are then
/// those a reader sees. Turn 0 is the page itself and maps every point to itself.
/// </summary>
/// <remarks>
/// The turn is the quarter turns of the direction the text runs in page space (y up): 1 is downward, 2 leftward, 3 upward (see <c>PdfHtmlTextWord.Turn</c>).
/// A page <c>/Rotate</c> of 90 turns upright content to run downward, so a table of such a page is found in frame 1. Frame coordinates stay inside
/// <c>[0, Width] x [0, Height]</c>, so rules that measure from the page edge (head and foot zones) keep their meaning.
/// </remarks>
internal readonly struct TableFrame
{
    private readonly double _pageW;
    private readonly double _pageH;

    internal TableFrame(int turn, double pageWidth, double pageHeight)
    {
        Turn = turn & 3;
        _pageW = pageWidth;
        _pageH = pageHeight;
    }

    internal int Turn { get; }

    /// <summary>The width of the page as the frame sees it.</summary>
    internal double Width => (Turn & 1) == 0 ? _pageW : _pageH;

    /// <summary>The height of the page as the frame sees it.</summary>
    internal double Height => (Turn & 1) == 0 ? _pageH : _pageW;

    /// <summary>A point of the page in the frame.</summary>
    internal (double X, double Y) Map(double x, double y) => Turn switch
    {
        1 => (_pageH - y, x),
        2 => (_pageW - x, _pageH - y),
        3 => (y, _pageW - x),
        _ => (x, y),
    };

    /// <summary>A point of the frame on the page.</summary>
    internal (double X, double Y) Unmap(double x, double y) => Turn switch
    {
        1 => (y, _pageH - x),
        2 => (_pageW - x, _pageH - y),
        3 => (_pageW - y, x),
        _ => (x, y),
    };

    internal PdfRectangle Map(PdfRectangle r) => Turn == 0 ? r : Box(Map(r.Left, r.Bottom), Map(r.Right, r.Top));

    internal PdfRectangle Unmap(PdfRectangle r) => Turn == 0 ? r : Box(Unmap(r.Left, r.Bottom), Unmap(r.Right, r.Top));

    private static PdfRectangle Box((double X, double Y) a, (double X, double Y) b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
}
