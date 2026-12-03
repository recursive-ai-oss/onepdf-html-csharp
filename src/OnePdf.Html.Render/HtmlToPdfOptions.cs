using OneRender.Layout;
using OneRender.Text;

namespace OnePdf.Html.Render;

/// <summary>
/// Options for an HTML to PDF conversion. Every property has a default that is safe for untrusted input; an instance is immutable once
/// built and can be shared between conversions and threads.
/// </summary>
/// <remarks>
/// Page size, orientation and margins left null defer to the document: its <c>@page</c> rules apply, and A4 with 0.5 inch margins
/// fills in what they leave out. Once set here, a value wins over the document's <c>@page</c> rule for the same property.
/// </remarks>
public sealed class HtmlToPdfOptions
{
    /// <summary>The options with every default.</summary>
    public static HtmlToPdfOptions Default { get; } = new();

    /// <summary>The page size. Default null: the document's <c>@page size</c>, else A4.</summary>
    public HtmlPageSize? PageSize { get; init; }

    /// <summary>Turns the page: <see cref="HtmlPageOrientation.Landscape"/> makes the longer edge the width. Default null: as the size says.</summary>
    public HtmlPageOrientation? Orientation { get; init; }

    /// <summary>The page margins. Default null: the document's <c>@page margin</c>, else 0.5 inch on every side.</summary>
    public HtmlMargins? Margins { get; init; }

    /// <summary>A running header drawn in the top margin. Default null: none. A <c>@page</c> margin box in the document with the same position is replaced.</summary>
    public HtmlHeaderFooter? Header { get; init; }

    /// <summary>A running footer drawn in the bottom margin. Default null: none.</summary>
    public HtmlHeaderFooter? Footer { get; init; }

    /// <summary>Which hyperlinks become clickable. Default <see cref="HtmlLinkPolicy.Web"/>.</summary>
    public HtmlLinkPolicy Links { get; init; } = HtmlLinkPolicy.Web;

    /// <summary>The bookmarks made from headings. Default: every heading level. Null: no outline.</summary>
    public HtmlOutlineOptions? Outline { get; init; } = new();

    /// <summary>The document title. Default null: the <c>&lt;title&gt;</c> of the HTML. PDF/UA and PDF/A level A need one.</summary>
    public string? Title { get; init; }

    /// <summary>The author. Default null: the HTML's <c>&lt;meta name="author"&gt;</c>, if any.</summary>
    public string? Author { get; init; }

    /// <summary>The subject. Default null: the HTML's <c>&lt;meta name="description"&gt;</c>, if any.</summary>
    public string? Subject { get; init; }

    /// <summary>The keywords. Default null: the HTML's <c>&lt;meta name="keywords"&gt;</c>, if any.</summary>
    public string? Keywords { get; init; }

    /// <summary>The producing application written to the file. Default <c>OnePdf.Html</c>.</summary>
    public string? Creator { get; init; } = "OnePdf.Html";

    /// <summary>The document language, a BCP 47 tag such as <c>en-US</c>. Default null: the <c>lang</c> attribute of the root element. PDF/UA and PDF/A level A need one.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// The creation date. Default null: none is written, because the converter never reads the clock and equal input then gives equal bytes.
    /// </summary>
    public DateTimeOffset? CreationDate { get; init; }

    /// <summary>Sixteen bytes for the file's <c>/ID</c>. Default null: derived from the title, so equal input gives equal bytes.</summary>
    public byte[]? DocumentId { get; init; }

    /// <summary>The identification to write. Default <see cref="HtmlPdfProfile.None"/>.</summary>
    public HtmlPdfProfile Profile { get; init; }

    /// <summary>Write the tag structure (headings, lists, tables, figures, links) that makes the file accessible. Default true; PDF/UA and PDF/A level A need it.</summary>
    public bool Tagged { get; init; } = true;

    /// <summary>Compress the streams. Default true.</summary>
    public bool Compress { get; init; } = true;

    /// <summary>Resolution in pixels per inch of the images that stand in for what PDF cannot express (blur, some filters, inline SVG), 24 to 600. Default 192.</summary>
    public double RasterDpi { get; init; } = 192;

    /// <summary>The most pages one document may have. Default 100,000; more fails with <see cref="HtmlToPdfFailure.Limit"/>.</summary>
    public int MaxPages { get; init; } = 100_000;

    /// <summary>
    /// Supplies a resource (a style sheet, an image or a font) by its absolute address, or null when the caller does not have it. It is asked
    /// first; when it returns null, the built-in loader runs: files below the input's folder, and the network where <see cref="Network"/> allows.
    /// Default none.
    /// </summary>
    public Func<string, byte[]?>? Resources { get; init; }

    /// <summary>Network access for resources. Default: none (a URL input is the exception, see <see cref="HtmlNetworkOptions"/>).</summary>
    public HtmlNetworkOptions Network { get; init; } = new();

    /// <summary>Bounds on the input and the resources. Default: see <see cref="HtmlResourceLimits"/>.</summary>
    public HtmlResourceLimits Limits { get; init; } = new();

    /// <summary>The fonts to use; null uses the packaged fonts.</summary>
    public IFontProvider? Fonts { get; init; }

    /// <summary>The layout engine to run; null uses the default.</summary>
    public ILayoutEngine? Layout { get; init; }

    /// <summary>The most inputs a batch converts at once; 0 means the smaller of 4 and the processor count. Default 0.</summary>
    public int MaxDegreeOfParallelism { get; init; }

    internal void Validate()
    {
        if (PageSize is { } s && !(s.Width >= 1 && s.Width <= 14400 && s.Height >= 1 && s.Height <= 14400))
        {
            throw new ArgumentOutOfRangeException(nameof(PageSize), "Each page edge must be 1 to 14,400 px.");
        }

        if (Margins is { } m && !(m.Top >= 0 && m.Right >= 0 && m.Bottom >= 0 && m.Left >= 0 && double.IsFinite(m.Top + m.Right + m.Bottom + m.Left)))
        {
            throw new ArgumentOutOfRangeException(nameof(Margins), "Margins must be finite and not negative.");
        }

        if (DocumentId is { Length: not 16 })
        {
            throw new ArgumentException("The document id must be 16 bytes.", nameof(DocumentId));
        }

        if (Profile != HtmlPdfProfile.None && !Tagged)
        {
            throw new ArgumentException("PDF/UA and PDF/A level A need a tagged document.", nameof(Profile));
        }

        if (!(RasterDpi >= 24 && RasterDpi <= 600))
        {
            throw new ArgumentOutOfRangeException(nameof(RasterDpi), "The raster resolution must be 24 to 600 dpi.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxPages, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxDegreeOfParallelism);
        ArgumentNullException.ThrowIfNull(Network);
        ArgumentNullException.ThrowIfNull(Limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.MaxInputBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.MaxResourceBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.MaxTotalBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(Limits.MaxResources);
        ArgumentOutOfRangeException.ThrowIfNegative(Network.MaxRedirects);
        if (Network.RequestTimeout <= TimeSpan.Zero || Network.TotalTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Network), "Timeouts must be positive.");
        }

        if (Outline is { } o)
        {
            if (o.MinLevel < 1 || o.MinLevel > 6 || o.MaxLevel < o.MinLevel || o.MaxLevel > 6)
            {
                throw new ArgumentOutOfRangeException(nameof(Outline), "Heading levels must be 1 to 6, the deepest not above the shallowest.");
            }

            ArgumentOutOfRangeException.ThrowIfLessThan(o.MaxEntries, 1);
        }

        CheckTemplate(Header, nameof(Header));
        CheckTemplate(Footer, nameof(Footer));
    }

    private static void CheckTemplate(HtmlHeaderFooter? t, string name)
    {
        if (t is null)
        {
            return;
        }

        foreach (string? s in new[] { t.Left, t.Center, t.Right })
        {
            if (s is { Length: > HtmlHeaderFooter.MaxTemplateLength })
            {
                throw new ArgumentException("A header or footer template is limited to " + HtmlHeaderFooter.MaxTemplateLength + " characters.", name);
            }
        }

        if (t.Html is { } html)
        {
            if (html.Length > HtmlHeaderFooter.MaxHtmlLength)
            {
                throw new ArgumentException("A header or footer Html template is limited to " + HtmlHeaderFooter.MaxHtmlLength + " characters.", name);
            }

            if (t.Left is not null || t.Center is not null || t.Right is not null)
            {
                throw new ArgumentException("Html replaces Left, Center and Right; set one or the other.", name);
            }
        }

        if (t.Style is null || t.Style.Contains('<', StringComparison.Ordinal) || t.Style.Contains('}', StringComparison.Ordinal) || t.Style.Contains('{', StringComparison.Ordinal))
        {
            throw new ArgumentException("The style must be CSS declarations, without '<', '{' or '}'.", name);
        }
    }
}
