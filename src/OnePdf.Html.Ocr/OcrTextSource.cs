using OneOcr;
using OnePdf.Text;

namespace OnePdf.Html.Ocr;

/// <summary>
/// A text source that uses the PDF's own text where it is usable and recognises text from the page picture where it is not (scanned pages, missing or
/// broken text layers). Set it as <see cref="PdfHtmlOptions.TextSource"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which pages.</b> In <see cref="OcrMode.Auto"/> (the default) the rules of <see cref="PdfHtmlTextSources.Assess"/> decide per page, from the page's own text
/// and, for a page with no text or with invisible text only, a small picture of it: a page with usable text is never recognised. <see cref="OcrMode.Always"/>
/// recognises every page and <see cref="OcrMode.Never"/> none.
/// </para>
/// <para>
/// <b>What comes back.</b> Words, lines and blocks in reading order with boxes in page points, line direction, header and footer roles, the kind of each block
/// (title, list) where the recognizer says, and tables with their grid. The words are what OneOcr reads from a picture of the page; <c>Origin</c> is
/// <see cref="PdfHtmlTextOrigin.Recognized"/>.
/// </para>
/// <para>
/// <b>Scripts.</b> The package alone reads Latin (with its accents), Greek and Cyrillic. Chinese, Japanese (also vertical), Korean, Arabic, Persian, Urdu, Hebrew
/// and nine Indic languages are read when the matching <c>RecursiveAI.OneOcr.Models.Cjk</c>, <c>.Arabic</c>, <c>.Hebrew</c> or <c>.Indic</c> package is added to
/// the application: each puts its model in <c>oneocr-models/</c> beside it and the default engine uses it. A script with no model installed is left unread and
/// reported (<c>ocr-language-unsupported</c>) when <see cref="OcrTextSourceOptions.Languages"/> names it; without languages, such lines are read as whatever the installed
/// models make of them.
/// </para>
/// <para>
/// <b>Threads and memory.</b> One instance is safe to share between threads and loads the models once. At most <see cref="OcrTextSourceOptions.MaxConcurrentPages"/>
/// pages are recognised at the same time. The text does not depend on the converter's degree of parallelism.
/// </para>
/// </remarks>
public sealed class OcrTextSource : IPdfHtmlTextSource, IDisposable
{
    private readonly OcrTextSourceOptions _options;
    private readonly Lazy<OcrEngine> _engine;
    private readonly SemaphoreSlim _gate;

    /// <summary>Creates a source with the default options: <see cref="OcrMode.Auto"/> at 300 dpi with the bundled models.</summary>
    public OcrTextSource()
        : this(new OcrTextSourceOptions())
    {
    }

    /// <summary>Creates a source.</summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    /// <exception cref="ArgumentException">A language is not a well-formed tag.</exception>
    public OcrTextSource(OcrTextSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _engine = new Lazy<OcrEngine>(() => options.Engine ?? OcrEngine.LoadBundled(), LazyThreadSafetyMode.ExecutionAndPublication);
        _gate = new SemaphoreSlim(options.MaxConcurrentPages);
    }

    /// <inheritdoc/>
    public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (_options.Mode == OcrMode.Never)
        {
            return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
        }

        string reason;
        if (_options.Mode == OcrMode.Always)
        {
            reason = "every page is recognised";
        }
        else
        {
            PdfHtmlTextLayerAssessment verdict = PdfHtmlTextSources.Assess(request, cancellationToken);
            if (!verdict.NeedsRecognition)
            {
                return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
            }

            reason = verdict.Message;
        }

        try
        {
            return Recognize(request, reason, cancellationToken);
        }
        catch (OcrException ex)
        {
            return Keep(request, Diagnostic(request, PdfSeverity.Error, "ocr-failed", "the page's text could not be recognised: " + ex.Message), cancellationToken);
        }
        catch (OneImage.ImageException ex)
        {
            return Keep(request, Diagnostic(request, PdfSeverity.Error, "ocr-render-failed", "the page could not be drawn for recognition: " + ex.Message), cancellationToken);
        }
    }

    /// <summary>Releases what the source holds. Models passed in <see cref="OcrTextSourceOptions.Engine"/> belong to the caller.</summary>
    public void Dispose() => _gate.Dispose();

    private PdfHtmlPageText Recognize(PdfHtmlTextRequest request, string reason, CancellationToken ct)
    {
        double pagePts = request.Width * request.Height;
        double dpi = _options.RenderDpi;
        double pixels = pagePts * dpi * dpi / (72.0 * 72.0);
        var notes = new List<PdfHtmlDiagnostic>();
        if (!(pixels <= _options.MaxPixels))
        {
            double lowered = Math.Floor(72.0 * Math.Sqrt(_options.MaxPixels / pagePts));
            if (!(lowered >= 36))
            {
                return Keep(request, Diagnostic(request, PdfSeverity.Error, "ocr-page-too-large", "the page is too large to draw for recognition within the pixel limit"), ct);
            }

            notes.Add(Diagnostic(request, PdfSeverity.Info, "ocr-dpi-reduced", $"the page was drawn at {lowered:0} dpi instead of {dpi:0} to stay within {_options.MaxPixels} pixels"));
            dpi = lowered;
        }

        _gate.Wait(ct);
        OcrPage page;
        int imageWidth;
        int imageHeight;
        try
        {
            OneImage.Image image = request.RenderPage(dpi, ct);
            imageWidth = image.Width;
            imageHeight = image.Height;
            double dpiX = imageWidth * 72.0 / request.Width;
            double dpiY = imageHeight * 72.0 / request.Height;
            var ocr = new OcrOptions
            {
                Dpi = dpiX,
                VerticalDpi = Math.Abs(dpiX - dpiY) > dpiX * 0.005 ? dpiY : null,
                MaxDegreeOfParallelism = _options.MaxDegreeOfParallelismPerPage,
                IncludeChars = false,
                Languages = _options.Languages.Count == 0 ? null : _options.Languages.ToArray(),
            };
            page = _engine.Value.Ocr(image, ocr, ct);
        }
        finally
        {
            _gate.Release();
        }

        foreach (OcrDiagnostic d in page.Diagnostics)
        {
            if (d.Code == OcrDiagnosticCodes.ScriptNotInstalled)
            {
                notes.Add(Diagnostic(request, PdfSeverity.Warning, "ocr-language-unsupported",
                    "a script of the document's languages has no recognizer installed, so its lines were left unread: " + d.Message));
            }
        }

        PdfHtmlPageText text = PageTextBuilder.Build(page, request.Width, request.Height, imageWidth, imageHeight, _options.MinWordConfidence);
        if (text.Blocks.Count == 0 && request.TextLayer.Blocks.Count > 0)
        {
            // Nothing was read. A damaged text layer is still better than a page with no text at all.
            notes.Add(Diagnostic(request, PdfSeverity.Warning, "ocr-empty", "recognition found no text on the page; the PDF's own text was kept"));
            PdfHtmlPageText own = PdfHtmlTextSources.TextLayer.GetPageText(request, ct);
            return new PdfHtmlPageText(own.Origin, own.Blocks) { Diagnostics = notes };
        }

        int words = 0;
        foreach (PdfHtmlTextBlock b in text.Blocks)
        {
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                words += l.Words.Count;
            }
        }

        notes.Add(Diagnostic(request, PdfSeverity.Info, "ocr-page", $"{words} words recognised from a {dpi:0} dpi picture ({reason})"));
        return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, text.Blocks) { Tables = text.Tables, Diagnostics = notes };
    }

    private static PdfHtmlPageText Keep(PdfHtmlTextRequest request, PdfHtmlDiagnostic note, CancellationToken ct)
    {
        PdfHtmlPageText own = PdfHtmlTextSources.TextLayer.GetPageText(request, ct);
        return new PdfHtmlPageText(own.Origin, own.Blocks) { Diagnostics = [note] };
    }

    private static PdfHtmlDiagnostic Diagnostic(PdfHtmlTextRequest request, PdfSeverity severity, string code, string message) =>
        new(severity, PdfHtmlDiagnosticSource.Converter, request.PageIndex, code, message);
}
