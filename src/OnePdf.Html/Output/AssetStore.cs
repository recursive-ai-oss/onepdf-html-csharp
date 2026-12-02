using System.Globalization;

namespace OnePdf.Html;

/// <summary>Collects the images one page produces and hands out the URL each is referred to by: a <c>data:</c> URI or a relative file path.</summary>
internal sealed class AssetStore
{
    private readonly IPdfHtmlSink _sink;
    private readonly PdfHtmlOptions _options;
    private readonly int _pageIndex;
    private readonly List<PdfHtmlAsset> _assets = [];
    private long _bytes;
    private int _count;

    internal AssetStore(IPdfHtmlSink sink, PdfHtmlOptions options, int pageIndex)
    {
        _sink = sink;
        _options = options;
        _pageIndex = pageIndex;
    }

    internal IReadOnlyList<PdfHtmlAsset> Assets => _assets;

    internal long Bytes => _bytes;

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
            return "data:" + mediaType + ";base64," + Convert.ToBase64String(data);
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

    /// <summary>Builds the page's element in <paramref name="context"/>'s builder; the caller serialises it.</summary>
    internal abstract RecursiveAI.OneHtml.Mutation.MutableNode Emit(EmitContext context);
}
