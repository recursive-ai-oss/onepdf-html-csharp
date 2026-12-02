namespace OnePdf.Html;

/// <summary>Maps rectangles from a page's default user space to the upright page space text extraction uses.</summary>
internal static class PageGeometry
{
    /// <summary>
    /// The crop box is the displayed area (ISO 32000-2 14.11.2); the page is turned clockwise by <c>/Rotate</c> for display (7.7.3.3) and scaled by <c>/UserUnit</c>.
    /// The result has its origin at the lower left of the displayed page, y up.
    /// </summary>
    internal static PdfRectangle ToDisplay(PdfPage page, PdfRectangle r)
    {
        PdfRectangle box = page.CropBox;
        double w = box.Width;
        double h = box.Height;
        double x0 = Math.Min(r.Left, r.Right) - box.Left;
        double x1 = Math.Max(r.Left, r.Right) - box.Left;
        double y0 = Math.Min(r.Bottom, r.Top) - box.Bottom;
        double y1 = Math.Max(r.Bottom, r.Top) - box.Bottom;
        int rot = ((page.Rotate % 360) + 360) % 360;
        double l;
        double b;
        double rr;
        double t;
        switch (rot)
        {
            case 90:
                l = y0;
                rr = y1;
                b = w - x1;
                t = w - x0;
                break;
            case 180:
                l = w - x1;
                rr = w - x0;
                b = h - y1;
                t = h - y0;
                break;
            case 270:
                l = h - y1;
                rr = h - y0;
                b = x0;
                t = x1;
                break;
            default:
                l = x0;
                rr = x1;
                b = y0;
                t = y1;
                break;
        }

        double u = page.UserUnit > 0 ? page.UserUnit : 1;
        return new PdfRectangle(l * u, b * u, rr * u, t * u);
    }
}
