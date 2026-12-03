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

    /// <summary>True when the font's name says bold (Bold, Black, Heavy, Semibold, Demi). Text recognised from a picture has no font and is not bold.</summary>
    public bool IsBold { get; init; }

    /// <summary>True when the font's name says italic or oblique.</summary>
    public bool IsItalic { get; init; }

    /// <summary>The PDF font name the word is set in (possibly with a subset tag), or null when the text did not come from a PDF font.</summary>
    public string? FontName { get; init; }

    /// <summary>The marked-content identifier of the word's first glyph, which ties it to the structure tree of a tagged file; -1 when it has none.</summary>
    public int MarkedContentId { get; init; } = -1;

    /// <summary>True when the word continues the previous word with no space between them (a superscript or an emphasised piece that the text layer cut out of a word).</summary>
    public bool NoSpaceBefore { get; init; }

    /// <summary>
    /// The quarter turns of the direction the word's text runs on the displayed page: 0 left to right (upright), 1 downward (the page is read with the
    /// head tilted to the right), 2 right to left upside down, 3 upward. Words that did not come from glyphs are 0.
    /// </summary>
    internal int Turn { get; init; }

    /// <summary>The quarter turn of a glyph's writing direction (see <see cref="Turn"/>); vertical writing counts as upright, it has its own handling.</summary>
    internal static int TurnOf(PdfTextGlyph g)
    {
        if (g.IsVertical)
        {
            return 0;
        }

        // The glyph space x axis is the writing direction; the matrix maps it to page space, y up. Fixed iteration order and plain comparisons keep this exact.
        double a = g.Matrix.A;
        double b = g.Matrix.B;
        if (!double.IsFinite(a + b) || (a == 0 && b == 0))
        {
            return 0;
        }

        double ax = Math.Abs(a);
        double ay = Math.Abs(b);
        if (ax >= ay)
        {
            return a >= 0 ? 0 : 2;
        }

        return b < 0 ? 1 : 3;
    }

    /// <summary>The fill colour of the word's first glyph as 0xRRGGBB, or -1 when unknown. Used to tell coloured headings from body text.</summary>
    internal int FillColor { get; init; } = -1;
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

    /// <summary>
    /// Adds a word of the text layer. A word whose glyphs change size by more than a fifth, or change between regular, bold and italic, is cut into pieces at
    /// the change (a footnote marker stuck to a word, a bold first syllable); the pieces carry <see cref="PdfHtmlTextWord.NoSpaceBefore"/>. The cut is only
    /// made when the glyphs' own text adds up to the word's text, so text that extraction rewrote (replacement text, folded forms) stays whole.
    /// </summary>
    private static void AddWord(List<PdfHtmlTextWord> words, PdfTextWord w, IReadOnlyList<PdfTextGlyph> glyphs)
    {
        int first = -1;
        if (w.GlyphIndices.Count > 0 && w.GlyphIndices[0] >= 0 && w.GlyphIndices[0] < glyphs.Count)
        {
            first = w.GlyphIndices[0];
        }

        if (first < 0)
        {
            words.Add(new PdfHtmlTextWord(w.Text, w.Bounds, 0, w.IsVisible));
            return;
        }

        PdfTextGlyph g0 = glyphs[first];
        if (w.GlyphIndices.Count > 1 && w.GlyphIndices.Count <= 256 && TrySplit(words, w, glyphs, g0))
        {
            return;
        }

        words.Add(new PdfHtmlTextWord(w.Text, w.Bounds, g0.Size, w.IsVisible)
        {
            IsBold = FontStyle.IsBold(g0.FontName),
            IsItalic = FontStyle.IsItalic(g0.FontName),
            FontName = g0.FontName,
            MarkedContentId = g0.MarkedContentId,
            Turn = PdfHtmlTextWord.TurnOf(g0),
            FillColor = g0.FillColor,
        });
    }

    private static bool TrySplit(List<PdfHtmlTextWord> words, PdfTextWord w, IReadOnlyList<PdfTextGlyph> glyphs, PdfTextGlyph g0)
    {
        int n = w.GlyphIndices.Count;
        bool bold0 = FontStyle.IsBold(g0.FontName);
        bool italic0 = FontStyle.IsItalic(g0.FontName);
        bool differs = false;
        int total = 0;
        for (int i = 0; i < n; i++)
        {
            int gi = w.GlyphIndices[i];
            if (gi < 0 || gi >= glyphs.Count)
            {
                return false;
            }

            PdfTextGlyph g = glyphs[gi];
            total += g.Text?.Length ?? 0;
            if (!differs && (Math.Abs(g.Size - g0.Size) > 0.2 * g0.Size || FontStyle.IsBold(g.FontName) != bold0 || FontStyle.IsItalic(g.FontName) != italic0))
            {
                differs = true;
            }
        }

        if (!differs || total != w.Text.Length)
        {
            return false;
        }

        // Cut the pieces first, then check that they add up to the word before adding any.
        var pieces = new List<(int Start, int End)>();
        int start = 0;
        for (int i = 1; i <= n; i++)
        {
            bool cut = i == n;
            if (!cut)
            {
                PdfTextGlyph a = glyphs[w.GlyphIndices[i - 1]];
                PdfTextGlyph b = glyphs[w.GlyphIndices[i]];
                cut = Math.Abs(b.Size - a.Size) > 0.2 * a.Size || FontStyle.IsBold(a.FontName) != FontStyle.IsBold(b.FontName) || FontStyle.IsItalic(a.FontName) != FontStyle.IsItalic(b.FontName);
            }

            if (cut)
            {
                pieces.Add((start, i));
                start = i;
            }
        }

        var sb = new System.Text.StringBuilder(w.Text.Length);
        var texts = new List<string>(pieces.Count);
        foreach ((int s, int e) in pieces)
        {
            sb.Clear();
            for (int i = s; i < e; i++)
            {
                sb.Append(glyphs[w.GlyphIndices[i]].Text);
            }

            texts.Add(sb.ToString());
        }

        if (!string.Concat(texts).Equals(w.Text, StringComparison.Ordinal))
        {
            return false;
        }

        for (int k = 0; k < pieces.Count; k++)
        {
            (int s, int e) = pieces[k];
            PdfTextGlyph g = glyphs[w.GlyphIndices[s]];
            double left = double.MaxValue;
            double bottom = double.MaxValue;
            double right = double.MinValue;
            double top = double.MinValue;
            for (int i = s; i < e; i++)
            {
                PdfRectangle r = glyphs[w.GlyphIndices[i]].Bounds;
                left = Math.Min(left, Math.Min(r.Left, r.Right));
                right = Math.Max(right, Math.Max(r.Left, r.Right));
                bottom = Math.Min(bottom, Math.Min(r.Bottom, r.Top));
                top = Math.Max(top, Math.Max(r.Bottom, r.Top));
            }

            words.Add(new PdfHtmlTextWord(texts[k], new PdfRectangle(left, bottom, right, top), g.Size, w.IsVisible)
            {
                IsBold = FontStyle.IsBold(g.FontName),
                IsItalic = FontStyle.IsItalic(g.FontName),
                FontName = g.FontName,
                MarkedContentId = g.MarkedContentId,
                NoSpaceBefore = k > 0,
                Turn = PdfHtmlTextWord.TurnOf(g),
                FillColor = g.FillColor,
            });
        }

        return true;
    }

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
                    AddWord(words, w, glyphs);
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
