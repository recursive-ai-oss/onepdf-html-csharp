using System.Globalization;

namespace OnePdf.Html.Render;

/// <summary>A page size, in CSS pixels (1/96 inch).</summary>
/// <remarks>The factories take the units a person thinks in. Sizes are checked when a conversion starts: each edge must be 1 to 14,400 px.</remarks>
public readonly record struct HtmlPageSize
{
    private const double PxPerInch = 96;
    private const double PxPerMillimeter = PxPerInch / 25.4;

    /// <summary>Creates a size from CSS pixels.</summary>
    /// <param name="width">The width in px.</param>
    /// <param name="height">The height in px.</param>
    public HtmlPageSize(double width, double height)
    {
        Width = width;
        Height = height;
    }

    /// <summary>The width in CSS px.</summary>
    public double Width { get; init; }

    /// <summary>The height in CSS px.</summary>
    public double Height { get; init; }

    /// <summary>ISO A3, 297 × 420 mm.</summary>
    public static HtmlPageSize A3 => FromMillimeters(297, 420);

    /// <summary>ISO A4, 210 × 297 mm.</summary>
    public static HtmlPageSize A4 => FromMillimeters(210, 297);

    /// <summary>ISO A5, 148 × 210 mm.</summary>
    public static HtmlPageSize A5 => FromMillimeters(148, 210);

    /// <summary>ISO B5, 176 × 250 mm.</summary>
    public static HtmlPageSize B5 => FromMillimeters(176, 250);

    /// <summary>US Letter, 8.5 × 11 inch.</summary>
    public static HtmlPageSize Letter => FromInches(8.5, 11);

    /// <summary>US Legal, 8.5 × 14 inch.</summary>
    public static HtmlPageSize Legal => FromInches(8.5, 14);

    /// <summary>US Tabloid, 11 × 17 inch.</summary>
    public static HtmlPageSize Tabloid => FromInches(11, 17);

    /// <summary>Creates a size from millimetres.</summary>
    public static HtmlPageSize FromMillimeters(double width, double height) => new(width * PxPerMillimeter, height * PxPerMillimeter);

    /// <summary>Creates a size from inches.</summary>
    public static HtmlPageSize FromInches(double width, double height) => new(width * PxPerInch, height * PxPerInch);

    /// <summary>Creates a size from PDF points (1/72 inch).</summary>
    public static HtmlPageSize FromPoints(double width, double height) => new(width * PxPerInch / 72, height * PxPerInch / 72);

    /// <summary>The same size turned so the longer edge is the width.</summary>
    public HtmlPageSize Landscape() => Width >= Height ? this : new HtmlPageSize(Height, Width);

    /// <summary>The same size turned so the longer edge is the height.</summary>
    public HtmlPageSize Portrait() => Height >= Width ? this : new HtmlPageSize(Height, Width);

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width:0.##} x {Height:0.##} px");
}

/// <summary>Page margins, in CSS pixels (1/96 inch).</summary>
public readonly record struct HtmlMargins
{
    private const double PxPerInch = 96;
    private const double PxPerMillimeter = PxPerInch / 25.4;

    /// <summary>Creates margins from CSS pixels.</summary>
    /// <param name="top">The top margin.</param>
    /// <param name="right">The right margin.</param>
    /// <param name="bottom">The bottom margin.</param>
    /// <param name="left">The left margin.</param>
    public HtmlMargins(double top, double right, double bottom, double left)
    {
        Top = top;
        Right = right;
        Bottom = bottom;
        Left = left;
    }

    /// <summary>The top margin in CSS px.</summary>
    public double Top { get; init; }

    /// <summary>The right margin in CSS px.</summary>
    public double Right { get; init; }

    /// <summary>The bottom margin in CSS px.</summary>
    public double Bottom { get; init; }

    /// <summary>The left margin in CSS px.</summary>
    public double Left { get; init; }

    /// <summary>No margins: the content reaches the page edge.</summary>
    public static HtmlMargins None => new(0, 0, 0, 0);

    /// <summary>The same margin, in CSS px, on every side.</summary>
    public static HtmlMargins All(double px) => new(px, px, px, px);

    /// <summary>The same margin, in millimetres, on every side.</summary>
    public static HtmlMargins FromMillimeters(double mm) => All(mm * PxPerMillimeter);

    /// <summary>Margins in millimetres.</summary>
    public static HtmlMargins FromMillimeters(double top, double right, double bottom, double left) =>
        new(top * PxPerMillimeter, right * PxPerMillimeter, bottom * PxPerMillimeter, left * PxPerMillimeter);

    /// <summary>The same margin, in inches, on every side.</summary>
    public static HtmlMargins FromInches(double inches) => All(inches * PxPerInch);

    /// <summary>Margins in inches.</summary>
    public static HtmlMargins FromInches(double top, double right, double bottom, double left) =>
        new(top * PxPerInch, right * PxPerInch, bottom * PxPerInch, left * PxPerInch);
}

/// <summary>Whether pages are taller than wide or the other way round.</summary>
public enum HtmlPageOrientation
{
    /// <summary>The longer edge is the height.</summary>
    Portrait = 0,

    /// <summary>The longer edge is the width.</summary>
    Landscape = 1,
}

/// <summary>Which hyperlinks become clickable links in the PDF.</summary>
public enum HtmlLinkPolicy
{
    /// <summary>Links to <c>http</c>, <c>https</c>, <c>mailto</c> and <c>tel</c> addresses, and links to anchors inside the document. Other schemes (<c>javascript:</c>, <c>file:</c>, <c>data:</c>, ...) and relative references are dropped. The default.</summary>
    Web = 0,

    /// <summary>Only links to anchors inside the document.</summary>
    InternalOnly = 1,

    /// <summary>Every link, whatever its scheme. A link is only data in a PDF, but a viewer may act on it.</summary>
    All = 2,

    /// <summary>No links; the link text is still marked as a link in the tag structure.</summary>
    None = 3,
}

/// <summary>The identification the PDF carries.</summary>
public enum HtmlPdfProfile
{
    /// <summary>A tagged PDF, not identified as PDF/UA or PDF/A. Written as a stream, so memory does not grow with the page count.</summary>
    None = 0,

    /// <summary>PDF/UA-1 (ISO 14289-1). Needs a title and a language, and fails with <see cref="HtmlToPdfFailure.ProfileViolation"/> if a rule is broken. The file is built in memory.</summary>
    PdfUA1 = 1,

    /// <summary>PDF/A-2a (ISO 19005-2, level A). Needs a title and a language. The file is built in memory.</summary>
    PdfA2a = 2,

    /// <summary>PDF/A-2a and PDF/UA-1 in one file. The file is built in memory.</summary>
    PdfA2aAndUA1 = 3,
}

/// <summary>Which headings become bookmarks.</summary>
/// <remarks>Entries are the rendered <c>h1</c> to <c>h6</c> elements in document order, nested by level and going to where each heading starts.</remarks>
public sealed class HtmlOutlineOptions
{
    /// <summary>The shallowest heading level that makes an entry, 1 to 6. Default 1.</summary>
    public int MinLevel { get; init; } = 1;

    /// <summary>The deepest heading level that makes an entry, 1 to 6. Default 6.</summary>
    public int MaxLevel { get; init; } = 6;

    /// <summary>The most entries written. Default 10,000.</summary>
    public int MaxEntries { get; init; } = 10_000;
}

/// <summary>
/// A running header or footer: up to three templates, one per position in the page margin.
/// </summary>
/// <remarks>
/// <para>
/// A template is an HTML fragment of text. Elements with these classes stand for values that change from page to page or document to
/// document: <c>pageNumber</c> (the page's number), <c>totalPages</c> (the page count) and <c>title</c> (the document title). Everything
/// else contributes its text, and <c>date</c> is <see cref="Date"/> (nothing when the caller gives none; the clock is never read). Style the
/// whole header or footer with <see cref="Style"/>. Example: <c>Page &lt;span class="pageNumber"&gt;&lt;/span&gt; of &lt;span class="totalPages"&gt;&lt;/span&gt;</c>.
/// </para>
/// <para>
/// A template that holds more than text, such as an image, a table, or an element with its own <c>class</c> or <c>style</c>, is carried by a
/// CSS running element (<c>position: running()</c> and <c>element()</c>) and drawn as HTML in its margin box. Its images go through the same
/// resource rules as the document's, so a remote image needs <see cref="HtmlToPdfOptions.Network"/> to be on. <see cref="Html"/> is one
/// such template across the whole margin.
/// </para>
/// <para>The header or footer is drawn in the page margin, so the margin must be tall enough for it (see <see cref="HtmlToPdfOptions.Margins"/>).</para>
/// </remarks>
public sealed class HtmlHeaderFooter
{
    /// <summary>The most characters one template may have.</summary>
    public const int MaxTemplateLength = 2048;

    /// <summary>The most characters <see cref="Html"/> may have.</summary>
    public const int MaxHtmlLength = 65536;

    /// <summary>
    /// One HTML template as wide as the page area, for a logo with a title beside it or a two-column footer. It replaces <see cref="Left"/>,
    /// <see cref="Center"/> and <see cref="Right"/>, which must then be null. Default null.
    /// </summary>
    public string? Html { get; init; }

    /// <summary>The text the <c>date</c> placeholder shows, or null for none. The converter never reads the clock, so the same input gives the same file.</summary>
    public string? Date { get; init; }

    /// <summary>The template at the left of the margin, or null.</summary>
    public string? Left { get; init; }

    /// <summary>The template in the middle of the margin, or null.</summary>
    public string? Center { get; init; }

    /// <summary>The template at the right of the margin, or null.</summary>
    public string? Right { get; init; }

    /// <summary>
    /// CSS declarations for the text, such as <c>font: 9pt sans-serif; color: #555</c>. Default <c>font-size: 9pt; color: #555</c>.
    /// It must not contain <c>&lt;</c>.
    /// </summary>
    public string Style { get; init; } = "font-size: 9pt; color: #555";

    /// <summary>A footer that reads "Page 3 of 12", centred.</summary>
    public static HtmlHeaderFooter PageXOfY() => new() { Center = "Page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span>" };

    /// <summary>A template with the same text in the centre.</summary>
    /// <param name="center">The template for the middle position.</param>
    public static HtmlHeaderFooter Centered(string center) => new() { Center = center };

    internal bool IsEmpty => string.IsNullOrWhiteSpace(Html) && string.IsNullOrWhiteSpace(Left) && string.IsNullOrWhiteSpace(Center) && string.IsNullOrWhiteSpace(Right);
}

/// <summary>Whether and how a conversion may fetch resources over the network.</summary>
/// <remarks>
/// A conversion started from a URL always fetches the page and the resources it refers to over <c>http</c> or <c>https</c>; for any other
/// input, nothing is fetched unless <see cref="Enabled"/> is set. Whatever the input, only <c>http</c> and <c>https</c> are used, at most
/// <see cref="MaxRedirects"/> redirects are followed (each checked again), responses are cut off at the size limits, and no connection is
/// made to a loopback, link-local, private or otherwise non-public address unless <see cref="AllowPrivateAddresses"/> is set. The one
/// exception: the host and port of a URL the caller named as the input are trusted, so a local test server can be converted. The address
/// is checked on the connection that is actually made, so a name that changes its answer between lookups gains nothing.
/// </remarks>
public sealed class HtmlNetworkOptions
{
    /// <summary>Allows fetching style sheets, images and fonts over <c>http</c> and <c>https</c> for file, string and stream input. Default false.</summary>
    public bool Enabled { get; init; }

    /// <summary>Allows connections to loopback, link-local, private-range and other non-public addresses. Default false.</summary>
    public bool AllowPrivateAddresses { get; init; }

    /// <summary>The longest one request may take, from sending to the last byte. Default 15 s.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The longest all requests of one conversion may take together. Default 60 s.</summary>
    public TimeSpan TotalTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The most redirects followed for one resource. Default 5.</summary>
    public int MaxRedirects { get; init; } = 5;

    /// <summary>The <c>User-Agent</c> header. Default <c>OnePdf.Html</c>.</summary>
    public string UserAgent { get; init; } = "OnePdf.Html";
}

/// <summary>Bounds on what one conversion reads: the input, and every style sheet, image or font it refers to.</summary>
public sealed class HtmlResourceLimits
{
    /// <summary>The largest HTML input, in bytes. Default 64 MiB.</summary>
    public long MaxInputBytes { get; init; } = 64L << 20;

    /// <summary>The largest single resource, in bytes. Default 32 MiB. A larger one is skipped with a diagnostic.</summary>
    public long MaxResourceBytes { get; init; } = 32L << 20;

    /// <summary>The most bytes all resources of one conversion may add up to. Default 256 MiB.</summary>
    public long MaxTotalBytes { get; init; } = 256L << 20;

    /// <summary>The most distinct resources one conversion may load. Default 500.</summary>
    public int MaxResources { get; init; } = 500;
}
