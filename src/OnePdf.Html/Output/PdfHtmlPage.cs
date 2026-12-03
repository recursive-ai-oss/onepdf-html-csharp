namespace OnePdf.Html;

/// <summary>An image or other file a page's HTML refers to by a relative path.</summary>
public sealed class PdfHtmlAsset
{
    internal PdfHtmlAsset(string path, string mediaType, byte[] data)
    {
        Path = path;
        MediaType = mediaType;
        Data = data;
    }

    /// <summary>The path relative to the HTML file, with forward slashes (for example <c>assets/page-0003-1.png</c>).</summary>
    public string Path { get; }

    /// <summary>The media type, for example <c>image/png</c>.</summary>
    public string MediaType { get; }

    /// <summary>The file's bytes.</summary>
    public ReadOnlyMemory<byte> Data { get; }
}

/// <summary>One converted page: an HTML fragment (a single element) and the files it refers to.</summary>
public sealed class PdfHtmlPage
{
    private readonly string _template;
    private readonly InlineAssets? _inline;
    private string? _html;

    internal PdfHtmlPage(int pageIndex, double width, double height, string template, InlineAssets? inline, IReadOnlyList<PdfHtmlAsset> assets, IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        PageIndex = pageIndex;
        Width = width;
        Height = height;
        _template = template;
        _inline = inline;
        Assets = assets;
        Diagnostics = diagnostics;
    }

    /// <summary>The page's markup as built: pictures that go inline are still placeholders.</summary>
    internal string Template => _template;

    internal PdfHtmlPage WithAssets(IReadOnlyList<PdfHtmlAsset> assets) => new(PageIndex, Width, Height, _template, _inline, assets, Diagnostics);

    internal PdfHtmlPage WithTemplate(string template) => new(PageIndex, Width, Height, template, _inline, Assets, Diagnostics);

    /// <summary>Writes <see cref="Html"/> to <paramref name="writer"/> without building the text of inline pictures in memory.</summary>
    internal void WriteHtml(TextWriter writer)
    {
        if (_html is not null || _inline is null)
        {
            writer.Write(_html ?? _template);
            return;
        }

        _inline.Write(_template, writer);
    }

    /// <summary>The zero-based index of the page in the PDF.</summary>
    public int PageIndex { get; }

    /// <summary>The width of the displayed page in points.</summary>
    public double Width { get; }

    /// <summary>The height of the displayed page in points.</summary>
    public double Height { get; }

    /// <summary>The page as HTML to place inside the body of a document; one element with the id <c>page-N</c> (N is the one-based page number).</summary>
    public string Html => _html ??= Expand();

    /// <summary>The files <see cref="Html"/> refers to; empty when assets are inline.</summary>
    public IReadOnlyList<PdfHtmlAsset> Assets { get; }

    /// <summary>What the converter dropped, repaired or reduced on this page.</summary>
    public IReadOnlyList<PdfHtmlDiagnostic> Diagnostics { get; }

    private string Expand()
    {
        if (_inline is null)
        {
            return _template;
        }

        using var writer = new StringWriter();
        _inline.Write(_template, writer);
        return writer.ToString();
    }
}

/// <summary>The frame of a document: everything around the pages.</summary>
public sealed class PdfHtmlDocumentShell
{
    internal PdfHtmlDocumentShell(string prefix, string suffix, string title)
    {
        Prefix = prefix;
        Suffix = suffix;
        Title = title;
    }

    /// <summary>Everything up to where the pages go: the doctype, <c>head</c> with the title, metadata and style, and the opening of <c>body</c>.</summary>
    public string Prefix { get; }

    /// <summary>Everything after the pages.</summary>
    public string Suffix { get; }

    /// <summary>The document title.</summary>
    public string Title { get; }
}

/// <summary>An HTML page that lists the converted pages with links, for outputs that put each page in its own file.</summary>
public sealed class PdfHtmlIndex
{
    internal PdfHtmlIndex(string html) => Html = html;

    /// <summary>A complete HTML document.</summary>
    public string Html { get; }
}

/// <summary>
/// Receives a conversion in page order. Pages arrive one at a time and are not kept by the converter, so a sink that writes them out
/// keeps memory flat however many pages there are. A sink is used by one conversion at a time, from one thread at a time.
/// </summary>
public interface IPdfHtmlSink
{
    /// <summary>Where images go: inline in the HTML or as files that this sink writes from <see cref="PdfHtmlPage.Assets"/>.</summary>
    PdfHtmlAssetMode AssetMode { get; }

    /// <summary>The prefix, ending in <c>/</c>, that asset paths start with when <see cref="AssetMode"/> is <see cref="PdfHtmlAssetMode.Files"/> (for example <c>assets/</c>).</summary>
    string AssetPathPrefix { get; }

    /// <summary>
    /// True when every page ends up in one HTML document, so the pages may share definitions (a picture used on several pages is written once).
    /// Default false.
    /// </summary>
    bool PagesShareDocument => false;

    /// <summary>The URL, relative to a page's own HTML, of the page with this zero-based index; used for links between pages.</summary>
    string GetPageUrl(int pageIndex);

    /// <summary>Called once before the first page.</summary>
    void BeginDocument(PdfHtmlDocumentShell shell);

    /// <summary>Called for each page in ascending page order.</summary>
    void WritePage(PdfHtmlPage page);

    /// <summary>Called once after the last page, with a page listing for sinks that make one file per page.</summary>
    void EndDocument(PdfHtmlIndex index);
}
