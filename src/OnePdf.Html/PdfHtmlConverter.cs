using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;

namespace OnePdf.Html;

/// <summary>
/// The low-level converter: one open PDF, converted page by page. Use it when you want to choose where the output goes (an <see cref="IPdfHtmlSink"/>),
/// convert single pages, or read a page's analysis. <see cref="PdfHtml"/> wraps it for the common cases.
/// A converter can be used from several threads at once; dispose it to release the file.
/// </summary>
public sealed class PdfHtmlConverter : IDisposable
{
    private const int MaxStoredDiagnostics = 10_000;

    private readonly DocumentContext _context;
    private readonly PageEmitter _emitter;
    private readonly ConcurrentDictionary<int, IReadOnlyList<PdfHtmlDiagnostic>> _pageDiagnostics = new();
    private readonly InlineSink _inlineSink = new();
    private bool _disposed;

    private PdfHtmlConverter(PdfDocument document, PdfHtmlOptions options, InputData input)
    {
        Options = options;
        Document = document;
        _context = new DocumentContext(document, options, input);
        _emitter = options.Mode == PdfHtmlMode.FixedLayout ? new FixedLayoutEmitter() : new SemanticEmitter();
        SetSelection(options.PageRanges.Resolve(document.Pages.Count));
    }

    /// <summary>The options this converter was opened with.</summary>
    public PdfHtmlOptions Options { get; }

    /// <summary>The open document, for reading what the converter does not expose.</summary>
    public PdfDocument Document { get; }

    /// <summary>The number of pages in the PDF.</summary>
    public int PageCount => Document.Pages.Count;

    /// <summary>The zero-based indices of the pages that are converted, ascending.</summary>
    public IReadOnlyList<int> SelectedPages => _context.SelectedPages;

    /// <summary>
    /// Everything reported so far: what OnePDF recorded about the file (document diagnostics first), then the converter's diagnostics page by page.
    /// At most 10,000 are kept.
    /// </summary>
    public IReadOnlyList<PdfHtmlDiagnostic> Diagnostics
    {
        get
        {
            var list = new List<PdfHtmlDiagnostic>();
            foreach (PdfDiagnostic d in Document.Diagnostics
                .OrderBy(static d => d.ObjectNumber).ThenBy(static d => d.Offset).ThenBy(static d => d.Message, StringComparer.Ordinal))
            {
                list.Add(new PdfHtmlDiagnostic(d.Severity, PdfHtmlDiagnosticSource.Pdf, -1, string.Empty,
                    d.Message + (d.ObjectNumber >= 0 ? $" (object {d.ObjectNumber})" : string.Empty) + (d.Offset >= 0 ? $" (offset {d.Offset})" : string.Empty)));
                if (list.Count >= MaxStoredDiagnostics)
                {
                    return list;
                }
            }

            foreach (int i in _pageDiagnostics.Keys.Order())
            {
                foreach (PdfHtmlDiagnostic d in _pageDiagnostics[i])
                {
                    list.Add(d);
                    if (list.Count >= MaxStoredDiagnostics)
                    {
                        return list;
                    }
                }
            }

            return list;
        }
    }

    /// <summary>Opens a PDF file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">Options; null means <see cref="PdfHtmlOptions.Default"/>.</param>
    /// <exception cref="PdfPasswordException">The document is encrypted and the password is missing or wrong.</exception>
    /// <exception cref="PdfFormatException">The file is not a PDF that can be read even after repair.</exception>
    public static PdfHtmlConverter Open(string path, PdfHtmlOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= PdfHtmlOptions.Default;
        options.Validate();
        PdfDocument doc = PdfDocument.Open(path, OpenOptions(options));
        return Create(doc, options, new InputData(path, options.MaxInputBytes));
    }

    /// <summary>Opens a PDF read from a stream, which is read to the end and not kept (it is left open).</summary>
    /// <exception cref="PdfHtmlLimitException">The stream holds more than <see cref="PdfHtmlOptions.MaxInputBytes"/>.</exception>
    public static PdfHtmlConverter Open(Stream stream, PdfHtmlOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= PdfHtmlOptions.Default;
        options.Validate();
        byte[] data = InputData.ReadAll(stream, options.MaxInputBytes);
        return Open(data, options);
    }

    /// <summary>Opens a PDF held in memory; the memory is referenced, not copied, and must not change while the converter is in use.</summary>
    public static PdfHtmlConverter Open(ReadOnlyMemory<byte> pdf, PdfHtmlOptions? options = null)
    {
        options ??= PdfHtmlOptions.Default;
        options.Validate();
        if (pdf.Length > options.MaxInputBytes)
        {
            throw new PdfHtmlLimitException($"The input is {pdf.Length} bytes; the limit is {options.MaxInputBytes}.");
        }

        PdfDocument doc = PdfDocument.Open(pdf, OpenOptions(options));
        return Create(doc, options, new InputData(pdf));
    }

    private static PdfHtmlConverter Create(PdfDocument doc, PdfHtmlOptions options, InputData input)
    {
        try
        {
            return new PdfHtmlConverter(doc, options, input);
        }
        catch
        {
            doc.Dispose();
            throw;
        }
    }

    private static PdfOpenOptions OpenOptions(PdfHtmlOptions o) => new() { Password = o.Password, Limits = o.Limits, Strict = o.Strict };

    private void SetSelection(IReadOnlyList<int> pages)
    {
        _context.SelectedPages = pages;
        _context.SelectedSet = [.. pages];
    }

    /// <summary>Analyses one page: its size, text, links and (on demand) display list. Both output modes use this.</summary>
    /// <param name="pageIndex">The zero-based page.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <exception cref="ArgumentOutOfRangeException">The page does not exist.</exception>
    /// <exception cref="PdfException">The page cannot be read.</exception>
    public PdfHtmlPageAnalysis Analyze(int pageIndex, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, PageCount);
        return PageAnalyzer.Analyze(_context, pageIndex, cancellationToken);
    }

    /// <summary>The document frame (head, metadata, style) the pages go into.</summary>
    public PdfHtmlDocumentShell CreateShell()
    {
        ThrowIfDisposed();
        return DocumentShellBuilder.Build(_context, _emitter);
    }

    /// <summary>
    /// Converts one page with images inline and links to other pages as <c>#page-N</c>. A page that cannot be read, or whose output passes a limit,
    /// comes back empty with an error diagnostic; the conversion of other pages is not affected.
    /// </summary>
    public PdfHtmlPage ConvertPage(int pageIndex, CancellationToken cancellationToken = default) => ConvertPage(pageIndex, _inlineSink, cancellationToken);

    /// <summary>Converts one page for <paramref name="sink"/>: its asset mode, asset paths and page URLs decide how images and links are written.</summary>
    public PdfHtmlPage ConvertPage(int pageIndex, IPdfHtmlSink sink, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, PageCount);
        cancellationToken.ThrowIfCancellationRequested();

        var assets = new AssetStore(sink, Options, pageIndex);
        PdfHtmlPageAnalysis? analysis = null;
        try
        {
            analysis = PageAnalyzer.Analyze(_context, pageIndex, cancellationToken);
            var builder = new HtmlBuilder(Options);
            var ctx = new EmitContext(_context, analysis, sink, builder, assets, cancellationToken);
            RecursiveAI.OneHtml.Mutation.MutableNode node = _emitter.Emit(ctx);
            string html = builder.Serialize(node);
            long total = (long)html.Length + assets.Bytes;
            if (total > Options.MaxOutputBytesPerPage)
            {
                throw new PdfHtmlLimitException($"Page {pageIndex + 1} would produce more than {Options.MaxOutputBytesPerPage} bytes.");
            }

            return Finish(pageIndex, analysis.Width, analysis.Height, html, assets.Assets, analysis.Diagnostics);
        }
        catch (Exception ex) when (ex is PdfException or PdfHtmlLimitException or RecursiveAI.OneHtml.Mutation.DomException)
        {
            // One bad page does not stop the document: it is written empty and the reason is reported.
            var diagnostics = new List<PdfHtmlDiagnostic>(analysis?.Diagnostics ?? [])
            {
                new(PdfSeverity.Error, PdfHtmlDiagnosticSource.Converter, pageIndex, "page-failed", "the page could not be converted and is empty: " + ex.Message),
            };
            string n = (pageIndex + 1).ToString(CultureInfo.InvariantCulture);
            double w = analysis?.Width ?? 0;
            double h = analysis?.Height ?? 0;
            var b = new HtmlBuilder();
            string html = b.Serialize(b.Element("section", ("id", "page-" + n), ("class", "page"), ("data-page", n), ("data-error", "true")));
            return Finish(pageIndex, w, h, html, [], diagnostics);
        }
    }

    private PdfHtmlPage Finish(int pageIndex, double w, double h, string html, IReadOnlyList<PdfHtmlAsset> assets, IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        _pageDiagnostics[pageIndex] = diagnostics;
        return new PdfHtmlPage(pageIndex, w, h, html, assets, diagnostics);
    }

    /// <summary>
    /// Converts the selected pages into <paramref name="sink"/> in page order. Pages are converted in parallel up to <see cref="PdfHtmlOptions.MaxDegreeOfParallelism"/>
    /// but only a few at a time are held, so memory does not grow with the page count; the output is the same at every degree.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled; pages already written stay written.</exception>
    public void ConvertTo(IPdfHtmlSink sink, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(sink);
        IReadOnlyList<int> pages = _context.SelectedPages;
        if (Options.PageRanges.ReachesBeyond(PageCount))
        {
            _pageDiagnostics[-1] = [new PdfHtmlDiagnostic(PdfSeverity.Warning, PdfHtmlDiagnosticSource.Converter, -1, "pages-out-of-range", $"the page selection reaches beyond the document's {PageCount} pages; those pages were ignored")];
        }

        PdfHtmlDocumentShell shell = CreateShell();
        sink.BeginDocument(shell);
        int degree = Options.EffectiveDegree();
        SharedImages? shared = sink.PagesShareDocument ? new SharedImages() : null;
        if (degree == 1 || pages.Count <= 1)
        {
            foreach (int i in pages)
            {
                PdfHtmlPage page = ConvertPage(i, sink, cancellationToken);
                sink.WritePage(shared?.Apply(page) ?? page);
            }
        }
        else
        {
            int window = degree * 2;
            for (int start = 0; start < pages.Count; start += window)
            {
                int count = Math.Min(window, pages.Count - start);
                var batch = new PdfHtmlPage[count];
                try
                {
                    Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = cancellationToken },
                        k => batch[k] = ConvertPage(pages[start + k], sink, cancellationToken));
                }
                catch (AggregateException ae) when (ae.InnerExceptions.Count > 0)
                {
                    ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
                }

                foreach (PdfHtmlPage p in batch)
                {
                    sink.WritePage(shared?.Apply(p) ?? p);
                }
            }
        }

        sink.EndDocument(DocumentShellBuilder.BuildIndex(_context, sink, shell));
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Closes the PDF.</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Document.Dispose();
        }
    }

    /// <summary>The sink behind <see cref="ConvertPage(int, CancellationToken)"/>: inline images, same-file page anchors.</summary>
    private sealed class InlineSink : IPdfHtmlSink
    {
        public PdfHtmlAssetMode AssetMode => PdfHtmlAssetMode.Inline;

        public string AssetPathPrefix => string.Empty;

        public string GetPageUrl(int pageIndex) => "#page-" + (pageIndex + 1).ToString(CultureInfo.InvariantCulture);

        public void BeginDocument(PdfHtmlDocumentShell shell) => throw new NotSupportedException();

        public void WritePage(PdfHtmlPage page) => throw new NotSupportedException();

        public void EndDocument(PdfHtmlIndex index) => throw new NotSupportedException();
    }
}
