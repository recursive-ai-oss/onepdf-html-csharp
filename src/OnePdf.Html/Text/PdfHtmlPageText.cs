using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>Where the text of a page came from.</summary>
public enum PdfHtmlTextOrigin
{
    /// <summary>The text layer of the PDF.</summary>
    TextLayer = 0,

    /// <summary>Text recognised from the page's picture.</summary>
    Recognized = 1,
}

/// <summary>A word with its geometry. Coordinates are in points in upright page space: origin at the lower left of the displayed page, y up, rotation applied.</summary>
public sealed class PdfHtmlTextWord
{
    /// <summary>Creates a word.</summary>
    /// <param name="text">The word's text in logical order.</param>
    /// <param name="bounds">The bounding box.</param>
    /// <param name="fontSize">The font size in points; 0 or less means "estimate it from the box".</param>
    /// <param name="isVisible">False for text that is painted invisibly (such as the text layer under a scanned page).</param>
    public PdfHtmlTextWord(string text, PdfRectangle bounds, double fontSize = 0, bool isVisible = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
        Bounds = bounds;
        FontSize = fontSize > 0 && double.IsFinite(fontSize) ? fontSize : Math.Max(1, bounds.Height / 1.1);
        IsVisible = isVisible;
    }

    /// <summary>The word's text in logical order.</summary>
    public string Text { get; }

    /// <summary>The bounding box in page space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The font size in points.</summary>
    public double FontSize { get; }

    /// <summary>False for text that is painted invisibly.</summary>
    public bool IsVisible { get; }
}

/// <summary>One cell of a <see cref="PdfHtmlTextTable"/>.</summary>
public sealed class PdfHtmlTextTableCell
{
    /// <summary>Creates a cell.</summary>
    /// <param name="row">The zero-based row of its first row.</param>
    /// <param name="column">The zero-based column of its first column.</param>
    /// <param name="rowSpan">How many rows it covers, at least 1.</param>
    /// <param name="columnSpan">How many columns it covers, at least 1.</param>
    /// <param name="bounds">The cell's box in page space.</param>
    /// <param name="words">The words in the cell, in reading order.</param>
    public PdfHtmlTextTableCell(int row, int column, int rowSpan, int columnSpan, PdfRectangle bounds, IReadOnlyList<PdfHtmlTextWord> words)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfLessThan(rowSpan, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columnSpan, 1);
        ArgumentNullException.ThrowIfNull(words);
        Row = row;
        Column = column;
        RowSpan = rowSpan;
        ColumnSpan = columnSpan;
        Bounds = bounds;
        Words = words;
    }

    /// <summary>The zero-based row of the cell's first row.</summary>
    public int Row { get; }

    /// <summary>The zero-based column of the cell's first column.</summary>
    public int Column { get; }

    /// <summary>How many rows the cell covers.</summary>
    public int RowSpan { get; }

    /// <summary>How many columns the cell covers.</summary>
    public int ColumnSpan { get; }

    /// <summary>The cell's box in page space (points, y up).</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The words of the cell in reading order; empty for an empty cell.</summary>
    public IReadOnlyList<PdfHtmlTextWord> Words { get; }
}

/// <summary>A table whose structure a text source knows: its grid and the words in each cell.</summary>
public sealed class PdfHtmlTextTable
{
    /// <summary>Creates a table.</summary>
    /// <param name="bounds">The table's box in page space.</param>
    /// <param name="rows">The number of rows.</param>
    /// <param name="columns">The number of columns.</param>
    /// <param name="cells">The cells in row-major order.</param>
    /// <param name="blockIndex">The index in <see cref="PdfHtmlPageText.Blocks"/> of the block that holds the table's text, or -1.</param>
    public PdfHtmlTextTable(PdfRectangle bounds, int rows, int columns, IReadOnlyList<PdfHtmlTextTableCell> cells, int blockIndex = -1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentNullException.ThrowIfNull(cells);
        Bounds = bounds;
        Rows = rows;
        Columns = columns;
        Cells = cells;
        BlockIndex = blockIndex;
    }

    /// <summary>The table's box in page space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The number of rows.</summary>
    public int Rows { get; }

    /// <summary>The number of columns.</summary>
    public int Columns { get; }

    /// <summary>The cells in row-major order.</summary>
    public IReadOnlyList<PdfHtmlTextTableCell> Cells { get; }

    /// <summary>The index in <see cref="PdfHtmlPageText.Blocks"/> of the block holding the table's text, or -1.</summary>
    public int BlockIndex { get; }
}

/// <summary>A line of words on one baseline, in logical order.</summary>
public sealed class PdfHtmlTextLine
{
    /// <summary>Creates a line.</summary>
    public PdfHtmlTextLine(IReadOnlyList<PdfHtmlTextWord> words, PdfRectangle bounds, PdfTextDirection direction = PdfTextDirection.LeftToRight, bool isVertical = false)
    {
        ArgumentNullException.ThrowIfNull(words);
        Words = words;
        Bounds = bounds;
        Direction = direction;
        IsVertical = isVertical;
    }

    /// <summary>The words in logical order.</summary>
    public IReadOnlyList<PdfHtmlTextWord> Words { get; }

    /// <summary>The bounding box in page space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The base direction of the line.</summary>
    public PdfTextDirection Direction { get; }

    /// <summary>True for vertical writing.</summary>
    public bool IsVertical { get; }

    /// <summary>The words joined by single spaces.</summary>
    public string Text => string.Join(' ', Words.Select(static w => w.Text));
}

/// <summary>What a text source knows a block to be beyond its role as header, footer or body. Text from the PDF's own layer is always <see cref="Unknown"/>.</summary>
public enum PdfHtmlTextBlockKind
{
    /// <summary>Not known; the converter decides from the text and its geometry.</summary>
    Unknown = 0,

    /// <summary>Running text.</summary>
    Text = 1,

    /// <summary>A title or heading.</summary>
    Title = 2,

    /// <summary>A list.</summary>
    List = 3,

    /// <summary>A form field's text.</summary>
    FormField = 4,
}

/// <summary>A paragraph-like region: lines in reading order.</summary>
public sealed class PdfHtmlTextBlock
{
    /// <summary>Creates a block.</summary>
    public PdfHtmlTextBlock(IReadOnlyList<PdfHtmlTextLine> lines, PdfRectangle bounds, PdfTextRole role = PdfTextRole.Body, bool isTable = false)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Lines = lines;
        Bounds = bounds;
        Role = role;
        IsTable = isTable;
    }

    /// <summary>The lines in reading order.</summary>
    public IReadOnlyList<PdfHtmlTextLine> Lines { get; }

    /// <summary>The bounding box in page space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>Header, footer or body.</summary>
    public PdfTextRole Role { get; }

    /// <summary>True when the block looks like a table.</summary>
    public bool IsTable { get; }

    /// <summary>What the text source knows the block to be; <see cref="PdfHtmlTextBlockKind.Unknown"/> when it does not say.</summary>
    public PdfHtmlTextBlockKind Kind { get; init; }

    /// <summary>The direction most of the block's lines run in.</summary>
    public PdfTextDirection Direction
    {
        get
        {
            int rtl = 0;
            foreach (PdfHtmlTextLine l in Lines)
            {
                if (l.Direction == PdfTextDirection.RightToLeft)
                {
                    rtl++;
                }
            }

            return rtl * 2 > Lines.Count ? PdfTextDirection.RightToLeft : PdfTextDirection.LeftToRight;
        }
    }
}

/// <summary>The text of one page as the converter's emitters consume it, whatever its source: extracted from the PDF or recognised.</summary>
public sealed class PdfHtmlPageText
{
    /// <summary>Creates the text of a page.</summary>
    public PdfHtmlPageText(PdfHtmlTextOrigin origin, IReadOnlyList<PdfHtmlTextBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        Origin = origin;
        Blocks = blocks;
    }

    /// <summary>Where the text came from.</summary>
    public PdfHtmlTextOrigin Origin { get; }

    /// <summary>The blocks in reading order.</summary>
    public IReadOnlyList<PdfHtmlTextBlock> Blocks { get; }

    /// <summary>Diagnostics the text source wants reported with the page.</summary>
    public IReadOnlyList<PdfHtmlDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>
    /// Tables a text source found whose structure it knows (recognised text: rows, columns and spans). Empty for text from the PDF's own layer, whose tables
    /// the converter finds from the text's geometry.
    /// </summary>
    public IReadOnlyList<PdfHtmlTextTable> Tables { get; init; } = [];

    internal static PdfHtmlPageText FromTextLayer(PdfPageText text)
    {
        IReadOnlyList<PdfTextGlyph> glyphs = text.Glyphs;
        var blocks = new List<PdfHtmlTextBlock>(text.Blocks.Count);
        foreach (PdfTextBlock b in text.Blocks)
        {
            var lines = new List<PdfHtmlTextLine>(b.Lines.Count);
            foreach (PdfTextLine l in b.Lines)
            {
                var words = new List<PdfHtmlTextWord>(l.Words.Count);
                foreach (PdfTextWord w in l.Words)
                {
                    double size = 0;
                    if (w.GlyphIndices.Count > 0 && w.GlyphIndices[0] >= 0 && w.GlyphIndices[0] < glyphs.Count)
                    {
                        size = glyphs[w.GlyphIndices[0]].Size;
                    }

                    words.Add(new PdfHtmlTextWord(w.Text, w.Bounds, size, w.IsVisible));
                }

                lines.Add(new PdfHtmlTextLine(words, l.Bounds, l.Direction, l.IsVertical));
            }

            blocks.Add(new PdfHtmlTextBlock(lines, b.Bounds, b.Role, b.IsTable));
        }

        return new PdfHtmlPageText(PdfHtmlTextOrigin.TextLayer, blocks);
    }
}

/// <summary>What a text source is given for one page.</summary>
public sealed class PdfHtmlTextRequest
{
    private readonly Func<double, CancellationToken, OneImage.Image> _render;

    internal PdfHtmlTextRequest(PdfPage page, int pageIndex, PdfPageText textLayer, double width, double height, Func<double, CancellationToken, OneImage.Image> render)
    {
        Page = page;
        PageIndex = pageIndex;
        TextLayer = textLayer;
        Width = width;
        Height = height;
        _render = render;
    }

    /// <summary>The page.</summary>
    public PdfPage Page { get; }

    /// <summary>The zero-based page index.</summary>
    public int PageIndex { get; }

    /// <summary>What OnePDF extracted from the PDF's own text for this page (glyphs retained).</summary>
    public PdfPageText TextLayer { get; }

    /// <summary>The width of the displayed page in points.</summary>
    public double Width { get; }

    /// <summary>The height of the displayed page in points.</summary>
    public double Height { get; }

    /// <summary>Draws the page at <paramref name="dpi"/> dots per inch, for a source that recognises text from the picture.</summary>
    /// <exception cref="OneImage.ImageException">The page cannot be drawn within the image limits.</exception>
    public OneImage.Image RenderPage(double dpi, CancellationToken cancellationToken = default) => _render(dpi, cancellationToken);
}

/// <summary>
/// Decides, for each page, whether the PDF's own text is used or text is recognised from the page, and supplies it. The converter calls it once per page,
/// possibly from several threads at once.
/// </summary>
public interface IPdfHtmlTextSource
{
    /// <summary>Returns the text of the page in the form the emitters consume.</summary>
    PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken);
}

/// <summary>The text sources the core package ships.</summary>
public static partial class PdfHtmlTextSources
{
    /// <summary>Uses the PDF's text layer as it is, whether or not it is any good.</summary>
    public static IPdfHtmlTextSource TextLayer { get; } = new TextLayerSource();

    /// <summary>
    /// Says whether a page's own text can be trusted, by its text alone (no picture is drawn): the page has at least one letter and none of the rules in
    /// <see cref="Assess"/> that read the text calls it garbled.
    /// </summary>
    public static bool IsTextLayerUsable(PdfPageText textLayer)
    {
        ArgumentNullException.ThrowIfNull(textLayer);
        TextStats s = TextStats.Of(textLayer);
        return s.Letters > 0 && JudgeText(s) is null;
    }

    private sealed class TextLayerSource : IPdfHtmlTextSource
    {
        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return PdfHtmlPageText.FromTextLayer(request.TextLayer);
        }
    }
}
