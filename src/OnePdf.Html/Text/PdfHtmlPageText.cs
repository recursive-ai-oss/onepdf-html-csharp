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
