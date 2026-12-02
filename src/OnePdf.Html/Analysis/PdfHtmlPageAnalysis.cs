using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>
/// A link on a page after the converter's safety rules were applied: the area it covers and the one place it may lead to.
/// </summary>
public sealed class PdfHtmlLink
{
    internal PdfHtmlLink(PdfRectangle bounds, string? href, int targetPage)
    {
        Bounds = bounds;
        Href = href;
        TargetPage = targetPage;
    }

    /// <summary>The area the link covers, in upright page space (points, y up, rotation applied).</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The kept external target (<c>http</c>, <c>https</c> or <c>mailto</c>), or null.</summary>
    public string? Href { get; }

    /// <summary>The zero-based page an internal link leads to, or -1.</summary>
    public int TargetPage { get; }
}

/// <summary>
/// Everything the converter works out about one page, once, for both emitters: the page's size, what OnePDF extracted from its text layer, the text
/// the text source chose to use, and the links that survived the safety rules. The display list is interpreted on first use only.
/// </summary>
public sealed class PdfHtmlPageAnalysis
{
    private readonly Lazy<PdfDisplayList> _displayList;

    internal PdfHtmlPageAnalysis(int pageIndex, PdfPage page, double width, double height, PdfPageText textLayer, PdfHtmlPageText text,
        IReadOnlyList<PdfHtmlLink> links, List<PdfHtmlDiagnostic> diagnostics, Func<PdfDisplayList> displayList)
    {
        PageIndex = pageIndex;
        Page = page;
        Width = width;
        Height = height;
        TextLayer = textLayer;
        Text = text;
        Links = links;
        Diagnostics = diagnostics;
        _displayList = new Lazy<PdfDisplayList>(displayList, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The zero-based page index.</summary>
    public int PageIndex { get; }

    /// <summary>The page.</summary>
    public PdfPage Page { get; }

    /// <summary>The width of the displayed page in points (crop box, rotation and user unit applied).</summary>
    public double Width { get; }

    /// <summary>The height of the displayed page in points.</summary>
    public double Height { get; }

    /// <summary>OnePDF's extraction of the page's own text, glyphs retained.</summary>
    public PdfPageText TextLayer { get; }

    /// <summary>The text the emitters use: the text layer or text the configured source recognised.</summary>
    public PdfHtmlPageText Text { get; }

    /// <summary>The links of the page in annotation order.</summary>
    public IReadOnlyList<PdfHtmlLink> Links { get; }

    /// <summary>What the analysis dropped, repaired or reduced; emitters add to a copy of it.</summary>
    public IReadOnlyList<PdfHtmlDiagnostic> Diagnostics { get; }

    internal List<PdfHtmlDiagnostic> DiagnosticList => (List<PdfHtmlDiagnostic>)Diagnostics;

    /// <summary>The page interpreted into a display list at scale 1, in points, annotation appearances included. Built on first use, then shared.</summary>
    public PdfDisplayList DisplayList => _displayList.Value;
}
