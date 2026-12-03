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

        return RenderPrepared(Prepare(pageIndex, sink, null, cancellationToken), cancellationToken);
    }

    /// <summary>One page between its analysis and its serialisation: what an emitter that joins pages keeps until its neighbour is known.</summary>
    private sealed class Prepared
    {
        internal int PageIndex;
        internal AssetStore Assets = null!;
        internal PdfHtmlPageAnalysis? Analysis;
        internal EmitContext? Context;
        internal HtmlBuilder? Builder;
        internal object? Model;
        internal Exception? Error;
    }

    private Prepared Prepare(int pageIndex, IPdfHtmlSink sink, SemanticFaces? faces, CancellationToken cancellationToken)
    {
        var p = new Prepared { PageIndex = pageIndex, Assets = new AssetStore(sink, Options, pageIndex, _context.AssetNonce) };
        try
        {
            p.Analysis = PageAnalyzer.Analyze(_context, pageIndex, cancellationToken);
            p.Builder = new HtmlBuilder(Options);
            p.Context = new EmitContext(_context, p.Analysis, sink, p.Builder, p.Assets, cancellationToken) { DocumentFaces = faces };
            if (_emitter.JoinsPages)
            {
                p.Model = _emitter.Prepare(p.Context);
            }
        }
        catch (Exception ex) when (ex is PdfException or PdfHtmlLimitException or RecursiveAI.OneHtml.Mutation.DomException)
        {
            p.Error = ex;
        }

        return p;
    }

    private PdfHtmlPage RenderPrepared(Prepared p, CancellationToken cancellationToken)
    {
        int pageIndex = p.PageIndex;
        try
        {
            if (p.Error is not null)
            {
                throw p.Error;
            }

            RecursiveAI.OneHtml.Mutation.MutableNode node = _emitter.JoinsPages ? _emitter.Render(p.Context!, p.Model!) : _emitter.Emit(p.Context!);
            string html = p.Builder!.Serialize(node);
            long total = (long)html.Length + p.Assets.InlineExpansion + p.Assets.Bytes;
            if (total > Options.MaxOutputBytesPerPage)
            {
                throw new PdfHtmlLimitException($"Page {pageIndex + 1} would produce more than {Options.MaxOutputBytesPerPage} bytes.");
            }

            return Finish(pageIndex, p.Analysis!.Width, p.Analysis.Height, html, p.Assets.Inline, p.Assets.Assets, p.Analysis.Diagnostics);
        }
        catch (Exception ex) when (ex is PdfException or PdfHtmlLimitException or RecursiveAI.OneHtml.Mutation.DomException)
        {
            // One bad page does not stop the document: it is written empty and the reason is reported.
            PdfHtmlPageAnalysis? analysis = p.Analysis;
            var diagnostics = new List<PdfHtmlDiagnostic>(analysis?.Diagnostics ?? [])
            {
                new(PdfSeverity.Error, PdfHtmlDiagnosticSource.Converter, pageIndex, "page-failed", "the page could not be converted and is empty: " + ex.Message),
            };
            string n = (pageIndex + 1).ToString(CultureInfo.InvariantCulture);
            double w = analysis?.Width ?? 0;
            double h = analysis?.Height ?? 0;
            var b = new HtmlBuilder();
            string html = b.Serialize(b.Element("section", ("id", "page-" + n), ("class", "page"), ("data-page", n), ("data-error", "true")));
            return Finish(pageIndex, w, h, html, null, [], diagnostics);
        }
    }

    private PdfHtmlPage Finish(int pageIndex, double w, double h, string html, InlineAssets? inline, IReadOnlyList<PdfHtmlAsset> assets, IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        _pageDiagnostics[pageIndex] = diagnostics;
        return new PdfHtmlPage(pageIndex, w, h, html, inline, assets, diagnostics);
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

        int degree = Options.EffectiveDegree();
        // What the pages share (the web fonts) is read first, so each is written once, in the document's style, however many pages use it.
        var sharedFiles = new List<PdfHtmlAsset>();
        SemanticFaces? faces = _emitter.PrepareDocument(_context, sink, degree, sharedFiles, cancellationToken);
        PdfHtmlDocumentShell shell = DocumentShellBuilder.Build(_context, _emitter, faces);
        sink.BeginDocument(shell);
        SharedImages? shared = sink.PagesShareDocument ? new SharedImages() : null;
        if (_emitter.JoinsPages)
        {
            ConvertJoined(sink, pages, degree, faces, sharedFiles, cancellationToken);
        }
        else if (degree == 1 || pages.Count <= 1)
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

    /// <summary>
    /// Converts pages for an emitter that joins what a page break cut (a paragraph, a list, a table): a window of pages is prepared in parallel, each page is
    /// joined to the one before it in page order, and a page is written once the page after it is known. Only the last page of a window waits for the next window.
    /// </summary>
    private void ConvertJoined(IPdfHtmlSink sink, IReadOnlyList<int> pages, int degree, SemanticFaces? faces, List<PdfHtmlAsset> sharedFiles, CancellationToken cancellationToken)
    {
        // Pages not yet written, in page order, from the last page that still has content: what a break cut is joined into that page, so it has to wait
        // for the pages after it even when they are emptied by the join and a window ends.
        var pending = new List<Prepared>();
        int window = Math.Max(1, degree * 2);
        for (int start = 0; start < pages.Count; start += window)
        {
            int count = Math.Min(window, pages.Count - start);
            var batch = new Prepared[count];
            if (degree == 1 || count == 1)
            {
                for (int k = 0; k < count; k++)
                {
                    batch[k] = Prepare(pages[start + k], sink, faces, cancellationToken);
                }
            }
            else
            {
                try
                {
                    Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = cancellationToken },
                        k => batch[k] = Prepare(pages[start + k], sink, faces, cancellationToken));
                }
                catch (AggregateException ae) when (ae.InnerExceptions.Count > 0)
                {
                    ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
                }
            }

            // A page whose content moved up into the one before it is empty; the next page continues what that one left, so it joins the last page that still has content.
            int beforeAt = pending.Count > 0 ? 0 : -1;
            int lastIndex = pending.Count > 0 ? pending[^1].PageIndex : -2;
            foreach (Prepared p in batch)
            {
                Prepared? before = beforeAt >= 0 ? pending[beforeAt] : null;
                if (before is not null && lastIndex + 1 == p.PageIndex && before.Model is not null && p.Model is not null)
                {
                    _emitter.Join(before.Model, p.Model);
                }

                pending.Add(p);
                if (p.Model is null || !_emitter.IsEmpty(p.Model) || beforeAt < 0)
                {
                    beforeAt = pending.Count - 1;
                }

                lastIndex = p.PageIndex;
            }

            if (start + count < pages.Count)
            {
                var ready = pending.GetRange(0, beforeAt);
                pending.RemoveRange(0, beforeAt);
                WriteReady(sink, ready, degree, sharedFiles, cancellationToken);
            }
        }

        WriteReady(sink, pending, degree, sharedFiles, cancellationToken);
    }

    private void WriteReady(IPdfHtmlSink sink, List<Prepared> ready, int degree, List<PdfHtmlAsset> sharedFiles, CancellationToken cancellationToken)
    {
        var pagesOut = new PdfHtmlPage[ready.Count];
        if (degree == 1 || ready.Count == 1)
        {
            for (int k = 0; k < ready.Count; k++)
            {
                pagesOut[k] = RenderPrepared(ready[k], cancellationToken);
            }
        }
        else
        {
            try
            {
                Parallel.For(0, ready.Count, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = cancellationToken },
                    k => pagesOut[k] = RenderPrepared(ready[k], cancellationToken));
            }
            catch (AggregateException ae) when (ae.InnerExceptions.Count > 0)
            {
                ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
            }
        }

        foreach (PdfHtmlPage p0 in pagesOut)
        {
            PdfHtmlPage p = p0;
            if (sharedFiles.Count > 0)
            {
                // The files the whole document shares (its web fonts) are written with the first page; every page's style refers to them by path.
                p = p.WithAssets([.. sharedFiles, .. p.Assets]);
                sharedFiles.Clear();
            }

            sink.WritePage(p);
        }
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
