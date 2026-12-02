using OneImage;
using OneImage.Pdf;

namespace OnePdf.Html;

/// <summary>Draws one page with OneImage.Pdf.</summary>
internal static class PageRasterizer
{
    /// <summary>
    /// Draws page <paramref name="pageIndex"/> at <paramref name="dpi"/>. The bridge reads the document itself, so each call parses the file again for
    /// the one page it draws.
    /// </summary>
    internal static Image Render(ReadOnlyMemory<byte> pdf, int pageIndex, double dpi, PdfHtmlOptions options, CancellationToken cancellationToken)
    {
        var renderOptions = new PdfRenderOptions
        {
            Dpi = dpi,
            FirstPage = pageIndex,
            PageCount = 1,
            Password = options.Password,
            DocumentLimits = options.Limits,
        };
        var config = new ImageConfiguration().Add(new PdfFormat(renderOptions));
        return Image.Load(pdf, new LoadOptions { Configuration = config }, cancellationToken);
    }

    /// <summary>The largest dpi not above <paramref name="dpi"/> at which a page of the given size has at most <paramref name="maxPixels"/> pixels.</summary>
    internal static double FitDpi(double dpi, double widthPt, double heightPt, long maxPixels)
    {
        double pixels = widthPt * dpi / 72.0 * (heightPt * dpi / 72.0);
        if (pixels <= maxPixels || pixels <= 0)
        {
            return dpi;
        }

        return Math.Max(1, Math.Floor(dpi * Math.Sqrt(maxPixels / pixels) * 100) / 100);
    }
}
