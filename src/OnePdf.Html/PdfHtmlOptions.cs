namespace OnePdf.Html;

/// <summary>Which kind of HTML a conversion writes.</summary>
public enum PdfHtmlMode
{
    /// <summary>Reflowing HTML: the text of each page as paragraphs and headings in reading order, with links and document metadata. No page images.</summary>
    Semantic = 0,

    /// <summary>Each page is a box of the page's size: vector content as SVG, images, and the page's text as real, selectable, positioned text in fonts built from the PDF's own glyphs.</summary>
    FixedLayout = 1,
}

/// <summary>How the PDF's fonts reach the HTML.</summary>
public enum PdfHtmlFontMode
{
    /// <summary>
    /// The glyph shapes the PDF draws are written as WOFF2 web fonts (subset to the glyphs a page uses), so text looks exactly like the PDF in any browser. Standard
    /// and other non-embedded fonts become web fonts from the substitute outlines OnePdf uses. This is the default.
    /// </summary>
    WebFonts = 0,

    /// <summary>
    /// No font is written: text is set in CSS font families chosen from each font's name (Helvetica and Arial as sans-serif, Times and Georgia as serif, Courier as
    /// monospace, with bold and italic from the name). Output is much smaller and the text uses the reader's own fonts, so letter shapes and widths differ from the
    /// PDF; every word is placed where the PDF has it. A glyph the extraction has no text for is not drawn.
    /// </summary>
    CssFamilies = 1,
}

/// <summary>How the output is split into files by the path-based conversion methods.</summary>
public enum PdfHtmlOutputLayout
{
    /// <summary>One HTML file holding every page.</summary>
    SingleFile = 0,

    /// <summary>A directory with one HTML file per page (<c>page-0001.html</c>, ...) and an <c>index.html</c> that links them.</summary>
    PagePerFile = 1,
}

/// <summary>Where images produced by the conversion are stored.</summary>
public enum PdfHtmlAssetMode
{
    /// <summary>Inside the HTML as <c>data:</c> URIs; the output needs no other file.</summary>
    Inline = 0,

    /// <summary>As separate files next to the HTML, referenced by relative paths.</summary>
    Files = 1,
}

/// <summary>What the reflowing output does with page headers and footers (text OnePDF finds repeated at the top or bottom of pages).</summary>
public enum PdfHtmlHeaderFooter
{
    /// <summary>Written apart from the text flow, marked with the ARIA roles <c>doc-pageheader</c> and <c>doc-pagefooter</c> so a reader or a style sheet can hide them.</summary>
    Mark = 0,

    /// <summary>Written as ordinary paragraphs where they stand.</summary>
    Keep = 1,

    /// <summary>Left out.</summary>
    Drop = 2,
}

/// <summary>How the reflowing output shows where one page ends and the next begins.</summary>
public enum PdfHtmlPageBoundaries
{
    /// <summary>A zero-size marker (<c>role="doc-pagebreak"</c>, id <c>page-N</c>) at each page start. Paragraphs, lists and tables that a page break cuts are written once.</summary>
    Marker = 0,

    /// <summary>Each page's content wrapped in a <c>section</c> with id <c>page-N</c>. A paragraph that continues onto the next page is still written once, inside the section it starts in.</summary>
    Section = 1,
}

/// <summary>How form fields are written in the reflowing output.</summary>
public enum PdfHtmlFormFields
{
    /// <summary>The field's name and value as text, in a paragraph that reads like a form line. Nothing in the output can be edited or sent.</summary>
    Text = 0,

    /// <summary>Real HTML controls (<c>input</c>, <c>textarea</c>, <c>select</c>) filled with the field values. They have no form action and no script.</summary>
    Controls = 1,

    /// <summary>Left out.</summary>
    None = 2,
}

/// <summary>How fonts of the PDF reach the reflowing output.</summary>
public enum PdfHtmlFontMapping
{
    /// <summary>Text keeps the reader's own font. Only monospace, serif and sans-serif runs that differ from the document's main family are marked with a generic CSS family.</summary>
    Generic = 0,

    /// <summary>No font information is written.</summary>
    None = 1,
}

/// <summary>
/// Options for a conversion. Every property has a default that is safe for untrusted input; an instance is immutable once built
/// and can be shared between conversions and threads.
/// </summary>
public sealed class PdfHtmlOptions
{
    /// <summary>The options with every default.</summary>
    public static PdfHtmlOptions Default { get; } = new();

    /// <summary>The kind of HTML to write. Default <see cref="PdfHtmlMode.Semantic"/>.</summary>
    public PdfHtmlMode Mode { get; init; } = PdfHtmlMode.Semantic;

    /// <summary>The pages to convert. Default: every page. Pages outside the document are ignored with a diagnostic.</summary>
    public PdfHtmlPageRanges PageRanges { get; init; } = PdfHtmlPageRanges.All;

    /// <summary>
    /// The password for an encrypted document, tried as the user password and then as the owner password. Null or empty means the empty password.
    /// A wrong password raises <see cref="PdfPasswordException"/> when the document is opened.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>The parsing and interpretation bounds of OnePDF. Default <see cref="PdfLimits.Default"/>.</summary>
    public PdfLimits Limits { get; init; } = PdfLimits.Default;

    /// <summary>When true, every repair OnePDF would make while reading the file raises <see cref="PdfFormatException"/> instead. Default false.</summary>
    public bool Strict { get; init; }

    /// <summary>The most bytes the input may have when it is read into memory (a path or a stream). Default 1 GiB.</summary>
    public long MaxInputBytes { get; init; } = 1L << 30;

    /// <summary>
    /// The most bytes one page may produce, HTML and assets together. A page over the bound is replaced by an empty page with an error diagnostic.
    /// Default 256 MiB.
    /// </summary>
    public long MaxOutputBytesPerPage { get; init; } = 256L << 20;

    /// <summary>The most asset files (or inline images) one page may produce; beyond it the remaining images are left out with a diagnostic. Default 4,096.</summary>
    public int MaxAssetsPerPage { get; init; } = 4096;

    /// <summary>
    /// The most pages converted at once. Pages are analysed in parallel and written in page order, so memory is bounded by this degree, not by the page count.
    /// 0 (the default) means the smaller of 4 and the number of processors; 1 converts on the calling thread. The output does not depend on it.
    /// </summary>
    public int MaxDegreeOfParallelism { get; init; }

    /// <summary>How the path-based methods split the output. Default <see cref="PdfHtmlOutputLayout.SingleFile"/>. Ignored by methods that take a sink or a stream.</summary>
    public PdfHtmlOutputLayout Layout { get; init; } = PdfHtmlOutputLayout.SingleFile;

    /// <summary>Where the path-based methods put images. Default <see cref="PdfHtmlAssetMode.Inline"/>. Ignored by methods that take a sink or a stream.</summary>
    public PdfHtmlAssetMode Assets { get; init; } = PdfHtmlAssetMode.Inline;

    /// <summary>The scale of fixed-layout pages: 1 is 96 CSS pixels per inch of page. Between 0.1 and 10. Default 1.</summary>
    public double Zoom { get; init; } = 1;

    /// <summary>
    /// Fixed-layout pages are drawn only when they scroll near the viewport (CSS <c>content-visibility</c>, no script), which keeps long
    /// documents quick to open. Each page keeps its size, so scrolling and links work as usual. Default false.
    /// </summary>
    public bool LazyPages { get; init; }

    /// <summary>How the PDF's fonts reach the output, in both modes: web fonts built from the PDF's glyphs (default) or CSS font families chosen by name.</summary>
    public PdfHtmlFontMode Fonts { get; init; } = PdfHtmlFontMode.WebFonts;

    /// <summary>The resolution of the page picture in fixed-layout mode, in dots per inch of page. Between 36 and 600. Default 144.</summary>
    public double RasterDpi { get; init; } = 144;

    /// <summary>The most pixels in one page picture; a page that would be larger is drawn at a lower resolution with a diagnostic. Default 2^26.</summary>
    public long MaxRasterPixels { get; init; } = 1L << 26;

    /// <summary>What the reflowing output does with headers and footers. Default <see cref="PdfHtmlHeaderFooter.Mark"/>.</summary>
    public PdfHtmlHeaderFooter HeadersAndFooters { get; init; } = PdfHtmlHeaderFooter.Mark;

    /// <summary>How the reflowing output marks page boundaries. Default <see cref="PdfHtmlPageBoundaries.Marker"/>.</summary>
    public PdfHtmlPageBoundaries PageBoundaries { get; init; } = PdfHtmlPageBoundaries.Marker;

    /// <summary>How the reflowing output writes form fields. Default <see cref="PdfHtmlFormFields.Text"/>.</summary>
    public PdfHtmlFormFields FormFields { get; init; } = PdfHtmlFormFields.Text;

    /// <summary>When true (the default) the reflowing output writes the text of notes, comments and other annotations as <c>aside</c> elements next to the text they sit on.</summary>
    public bool Annotations { get; init; } = true;

    /// <summary>Whether the reflowing output marks runs whose font differs from the document main family with a generic CSS family. Fixed-layout output does not use it: each of its spans is set in a family chosen from its own font (see <see cref="Fonts"/>). Default <see cref="PdfHtmlFontMapping.Generic"/>.</summary>
    public PdfHtmlFontMapping FontMapping { get; init; } = PdfHtmlFontMapping.Generic;

    /// <summary>
    /// Decides per page whether the PDF's own text is used or text is recognised instead. Default null: the text layer of the PDF
    /// (<see cref="PdfHtmlTextSources.TextLayer"/>).
    /// </summary>
    public IPdfHtmlTextSource? TextSource { get; init; }

    internal int EffectiveDegree()
    {
        int d = MaxDegreeOfParallelism;
        if (d <= 0)
        {
            d = Math.Min(4, Environment.ProcessorCount);
        }

        return Math.Max(1, d);
    }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(PageRanges);
        ArgumentNullException.ThrowIfNull(Limits);
        if (!(Zoom >= 0.1 && Zoom <= 10))
        {
            throw new ArgumentOutOfRangeException(nameof(Zoom), Zoom, "Zoom must be between 0.1 and 10.");
        }

        if (!(RasterDpi >= 36 && RasterDpi <= 600))
        {
            throw new ArgumentOutOfRangeException(nameof(RasterDpi), RasterDpi, "RasterDpi must be between 36 and 600.");
        }

        if (MaxInputBytes <= 0 || MaxOutputBytesPerPage <= 0 || MaxAssetsPerPage < 0 || MaxRasterPixels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxInputBytes), "Limits must be positive.");
        }
    }
}
