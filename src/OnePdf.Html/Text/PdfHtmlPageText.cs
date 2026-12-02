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
public static class PdfHtmlTextSources
{
    /// <summary>Uses the PDF's text layer as it is, whether or not it is any good.</summary>
    public static IPdfHtmlTextSource TextLayer { get; } = new TextLayerSource();

    /// <summary>
    /// Says whether a page's own text can be trusted: the page has at least one word, and fewer than half of its letters are
    /// replacement characters (U+FFFD), which is what extraction gives when no font source knew the character.
    /// </summary>
    public static bool IsTextLayerUsable(PdfPageText textLayer)
    {
        ArgumentNullException.ThrowIfNull(textLayer);
        long total = 0;
        long broken = 0;
        foreach (PdfTextBlock b in textLayer.Blocks)
        {
            foreach (PdfTextLine l in b.Lines)
            {
                foreach (char c in l.Text)
                {
                    if (char.IsWhiteSpace(c))
                    {
                        continue;
                    }

                    total++;
                    if (c == '\uFFFD')
                    {
                        broken++;
                    }
                }
            }
        }

        return total > 0 && broken * 2 < total;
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
