using System.Globalization;

namespace OnePdf.Html;

/// <summary>Collects the images one page produces and hands out the URL each is referred to by: a <c>data:</c> URI or a relative file path.</summary>
internal sealed class AssetStore
{
    private readonly IPdfHtmlSink _sink;
    private readonly PdfHtmlOptions _options;
    private readonly int _pageIndex;
    private readonly List<PdfHtmlAsset> _assets = [];
    private readonly string _nonce;
    private List<byte[]>? _inline;
    private long _inlineExpansion;
    private long _bytes;
    private int _count;

    internal AssetStore(IPdfHtmlSink sink, PdfHtmlOptions options, int pageIndex, string nonce)
    {
        _sink = sink;
        _options = options;
        _pageIndex = pageIndex;
        _nonce = nonce;
    }

    internal IReadOnlyList<PdfHtmlAsset> Assets => _assets;

    internal long Bytes => _bytes;

    /// <summary>The inline images of the page, which the page's HTML refers to by placeholder; null when there are none.</summary>
    internal InlineAssets? Inline => _inline is null ? null : new InlineAssets(_nonce, _inline);

    /// <summary>How many more characters the page's HTML has once the inline images are written into it than it has now, with their placeholders.</summary>
    internal long InlineExpansion => _inlineExpansion;

    /// <summary>
    /// Adds an image; returns its URL, or null when the page's asset count is used up. A <paramref name="name"/> built from the file's content
    /// names the file after it, so pages that use the same picture refer to the same file.
    /// </summary>
    /// <exception cref="PdfHtmlLimitException">The page's output would pass <see cref="PdfHtmlOptions.MaxOutputBytesPerPage"/>.</exception>
    internal string? Add(string mediaType, string extension, byte[] data, string? name = null)
    {
        if (_count >= _options.MaxAssetsPerPage)
        {
            return null;
        }

        _bytes += data.Length;
        if (_bytes > _options.MaxOutputBytesPerPage)
        {
            throw new PdfHtmlLimitException($"Page {_pageIndex + 1} would produce more than {_options.MaxOutputBytesPerPage} bytes.");
        }

        _count++;
        if (_sink.AssetMode == PdfHtmlAssetMode.Inline)
        {
            // The picture is not turned into text here: a page with large pictures would hold each as a string several times over (the text, the markup
            // around it, the serialised page). The page carries a placeholder that the sink replaces with the picture's base64 text while it writes.
            _inline ??= [];
            string placeholder = InlineAssets.Placeholder(_nonce, _inline.Count);
            _inline.Add(data);
            _inlineExpansion += InlineAssets.Base64Length(data.Length) - (_nonce.Length + InlineAssets.IndexDigits);
            return "data:" + mediaType + ";base64," + placeholder;
        }

        string path = name is not null
            ? _sink.AssetPathPrefix + "img-" + name + "." + extension
            : _sink.AssetPathPrefix + "page-" + (_pageIndex + 1).ToString("D4", CultureInfo.InvariantCulture) + "-" + _count.ToString(CultureInfo.InvariantCulture) + "." + extension;
        _assets.Add(new PdfHtmlAsset(path, mediaType, data));
        return path;
    }
}

/// <summary>What an emitter needs to write one page.</summary>
internal sealed class EmitContext
{
    internal EmitContext(DocumentContext document, PdfHtmlPageAnalysis analysis, IPdfHtmlSink sink, HtmlBuilder builder, AssetStore assets, CancellationToken cancellationToken)
    {
        Document = document;
        Analysis = analysis;
        Sink = sink;
        Builder = builder;
        Assets = assets;
        CancellationToken = cancellationToken;
    }

    internal DocumentContext Document { get; }

    internal PdfHtmlPageAnalysis Analysis { get; }

    internal IPdfHtmlSink Sink { get; }

    internal HtmlBuilder Builder { get; }

    internal AssetStore Assets { get; }

    internal CancellationToken CancellationToken { get; }

    /// <summary>The web fonts of the whole document when the converter built them before the pages (see <see cref="PageEmitter.PrepareDocument"/>); null for a page converted on its own.</summary>
    internal SemanticFaces? DocumentFaces { get; init; }

    internal PdfHtmlOptions Options => Document.Options;

    internal void Report(PdfSeverity severity, string code, string message) =>
        Analysis.DiagnosticList.Add(new PdfHtmlDiagnostic(severity, PdfHtmlDiagnosticSource.Converter, Analysis.PageIndex, code, message));

    /// <summary>The URL a link leads to, or null (with a diagnostic) when it must be dropped.</summary>
    internal string? ResolveHref(PdfHtmlLink link)
    {
        if (link.Href is not null)
        {
            return link.Href;
        }

        if (link.TargetPage >= 0 && Document.SelectedSet.Contains(link.TargetPage))
        {
            return Sink.GetPageUrl(link.TargetPage);
        }

        Report(PdfSeverity.Info, "link-dropped", "a link to a page that is not part of this conversion was dropped");
        return null;
    }
}

/// <summary>Turns one analysed page into the HTML of that page. Emitters hold no per-page state, so one instance serves every thread.</summary>
internal abstract class PageEmitter
{
    /// <summary>The stylesheet text for the document head.</summary>
    internal abstract string Css { get; }

    /// <summary>The class on <c>body</c>.</summary>
    internal abstract string BodyClass { get; }

    /// <summary>True when the pages go inside a <c>main</c> landmark, so the document has one for assistive technology.</summary>
    internal virtual bool WrapInMain => false;

    /// <summary>The stylesheet text for the document head of this document. Defaults to <see cref="Css"/>.</summary>
    internal virtual string CssFor(DocumentContext document) => Css;

    /// <summary>
    /// Reads what the whole document shares before any page is written (the web fonts, for instance). Called once by a conversion of the document; the result
    /// goes to <see cref="CssFor(DocumentContext, SemanticFaces?)"/> and to every page's context. <paramref name="files"/> receives the files it needs the sink to keep.
    /// </summary>
    internal virtual SemanticFaces? PrepareDocument(DocumentContext document, IPdfHtmlSink sink, int degree, List<PdfHtmlAsset> files, CancellationToken cancellationToken) => null;

    /// <summary>The stylesheet text for the document head when the document's shared parts are known. Defaults to <see cref="CssFor(DocumentContext)"/>.</summary>
    internal virtual string CssFor(DocumentContext document, SemanticFaces? faces) => CssFor(document);

    /// <summary>
    /// True for an emitter that builds a model of each page first and joins a page to its predecessor before writing it, so what a page break cuts
    /// (a paragraph, a list, a table) is written once. Such an emitter implements <see cref="Prepare"/>, <see cref="Join"/> and <see cref="Render"/>.
    /// </summary>
    internal virtual bool JoinsPages => false;

    /// <summary>Builds the model of one page. Called once per page, possibly on several threads.</summary>
    internal virtual object Prepare(EmitContext context) => throw new NotSupportedException();

    /// <summary>True when a prepared page has no content left (it all continued the page before), so a later page continues from the page before it.</summary>
    internal virtual bool IsEmpty(object model) => false;

    /// <summary>Joins the model of a page to the model of the page that follows it directly. Called in page order on one thread.</summary>
    internal virtual void Join(object previous, object next) => throw new NotSupportedException();

    /// <summary>Writes a prepared (and joined) page into the context's builder.</summary>
    internal virtual RecursiveAI.OneHtml.Mutation.MutableNode Render(EmitContext context, object model) => throw new NotSupportedException();

    /// <summary>Builds the page's element in <paramref name="context"/>'s builder; the caller serialises it.</summary>
    internal abstract RecursiveAI.OneHtml.Mutation.MutableNode Emit(EmitContext context);
}
