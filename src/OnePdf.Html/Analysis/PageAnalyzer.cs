using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>Works out a page once: size, text, links.</summary>
internal static class PageAnalyzer
{
    internal static PdfHtmlPageAnalysis Analyze(DocumentContext ctx, int pageIndex, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PdfPage page = ctx.Document.Pages[pageIndex];
        PdfPageSize size = page.GetDisplaySize();
        PdfPageText layer = ctx.Extractor.ExtractPage(pageIndex, cancellationToken);
        double width = layer.Width > 0 ? layer.Width : size.Width;
        double height = layer.Height > 0 ? layer.Height : size.Height;

        var diagnostics = new List<PdfHtmlDiagnostic>();
        foreach (PdfDiagnostic d in layer.Diagnostics)
        {
            diagnostics.Add(new PdfHtmlDiagnostic(d.Severity, PdfHtmlDiagnosticSource.Pdf, pageIndex, string.Empty, d.Message));
        }

        var request = new PdfHtmlTextRequest(page, pageIndex, layer, width, height,
            (dpi, ct) => PageRasterizer.Render(ctx.Input.GetBytes(), pageIndex, dpi, ctx.Options, ct));
        PdfHtmlPageText text = ctx.TextSource.GetPageText(request, cancellationToken);
        diagnostics.AddRange(text.Diagnostics.Select(d => d.PageIndex == pageIndex ? d : d with { PageIndex = pageIndex }));

        List<PdfHtmlLink> links = ReadLinks(ctx, page, pageIndex, diagnostics);

        return new PdfHtmlPageAnalysis(pageIndex, page, width, height, layer, text, links, diagnostics, () =>
        {
            var list = new PdfDisplayList();
            page.Interpret(list, new PdfInterpretOptions(), CancellationToken.None);
            return list;
        });
    }

    private static List<PdfHtmlLink> ReadLinks(DocumentContext ctx, PdfPage page, int pageIndex, List<PdfHtmlDiagnostic> diagnostics)
    {
        var links = new List<PdfHtmlLink>();
        foreach (PdfAnnotation a in page.Annotations)
        {
            if (a.Subtype != "Link")
            {
                continue;
            }

            PdfRectangle bounds = PageGeometry.ToDisplay(page, a.Rect);
            PdfAction? action = a.Action;
            string? actionType = action?.ActionType;
            if (actionType == "JavaScript")
            {
                Drop(diagnostics, pageIndex, "link-dropped", "a link that runs JavaScript was dropped; PDF scripts are never converted");
                continue;
            }

            string? uri = a.Uri;
            if (uri is not null)
            {
                if (LinkPolicy.TryAcceptUri(uri, out string href, out string reason))
                {
                    links.Add(new PdfHtmlLink(bounds, href, -1));
                }
                else
                {
                    Drop(diagnostics, pageIndex, "link-dropped", "a link was dropped: " + reason);
                }

                continue;
            }

            PdfDestination? dest = a.Destination ?? action?.Destination;
            if (dest is not null)
            {
                if (dest.IsRemotePage || dest.PageIndex < 0 || dest.PageIndex >= ctx.Document.Pages.Count)
                {
                    Drop(diagnostics, pageIndex, "link-dropped", "a link to a place outside this document or to a missing page was dropped");
                }
                else
                {
                    links.Add(new PdfHtmlLink(bounds, null, dest.PageIndex));
                }

                continue;
            }

            if (actionType is not null)
            {
                Drop(diagnostics, pageIndex, "link-dropped", $"a link with the '{actionType}' action was dropped; only web, mail and in-document links are kept");
            }
        }

        return links;
    }

    private static void Drop(List<PdfHtmlDiagnostic> diagnostics, int pageIndex, string code, string message) =>
        diagnostics.Add(new PdfHtmlDiagnostic(PdfSeverity.Warning, PdfHtmlDiagnosticSource.Converter, pageIndex, code, message));
}
