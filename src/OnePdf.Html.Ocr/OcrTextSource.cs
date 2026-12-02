namespace OnePdf.Html.Ocr;

/// <summary>
/// A text source that uses the PDF's own text where it is usable and recognises text from the page picture where it is not (scanned pages, missing or
/// broken text layers). Set it as <see cref="PdfHtmlOptions.TextSource"/>.
/// </summary>
/// <remarks>
/// This version has no recognizer wired in yet: a page whose text layer is unusable comes out with no text and a <c>no-recognizer</c> diagnostic.
/// Pages with a usable text layer convert exactly as they do without this source.
/// </remarks>
public sealed class OcrTextSource : IPdfHtmlTextSource
{
    /// <inheritdoc/>
    public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (PdfHtmlTextSources.IsTextLayerUsable(request.TextLayer))
        {
            return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
        }

        return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, [])
        {
            Diagnostics =
            [
                new PdfHtmlDiagnostic(PdfSeverity.Warning, PdfHtmlDiagnosticSource.Converter, request.PageIndex, "no-recognizer",
                    "the page has no usable text and no recognizer is available to read it from the page picture"),
            ],
        };
    }
}
