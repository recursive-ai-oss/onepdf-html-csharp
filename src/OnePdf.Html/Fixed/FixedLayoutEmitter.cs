using System.Globalization;
using OneImage;
using OnePdf.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// Fixed-layout output: each page is a box of the page's size, a picture of the page as its background and the page's text over it as transparent,
/// positioned words. Selecting and copying gives the page's text; the picture gives its look.
/// </summary>
internal sealed class FixedLayoutEmitter : PageEmitter
{
    // CSS pixels per point.
    private const double PxPerPt = 96.0 / 72.0;

    internal override string BodyClass => "onepdf-fixed";

    internal override string Css =>
        "body{margin:0;background:#8a8a8a}" +
        ".page{position:relative;overflow:hidden;margin:16px auto;background:#fff}" +
        ".page>img.bg{position:absolute;left:0;top:0;width:100%;height:100%;user-select:none}" +
        ".page p.l{margin:0;padding:0}" +
        ".page span.w{position:absolute;white-space:pre;color:transparent;font-family:sans-serif;transform-origin:0 0}" +
        ".page span.w::selection{background:rgba(51,144,255,.35)}" +
        ".page a.lk{position:absolute;display:block}";

    internal override MutableNode Emit(EmitContext c)
    {
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
        double f = PxPerPt * c.Options.Zoom;
        string n = (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        MutableNode page = b.Element("section", ("id", "page-" + n), ("class", "page"), ("data-page", n),
            ("style", "width:" + CssFormat.Px(a.Width * f) + ";height:" + CssFormat.Px(a.Height * f)));

        AddPicture(c, page, a.PageIndex == 0);

        double pageTop = a.Height;
        foreach (PdfHtmlTextBlock block in a.Text.Blocks)
        {
            c.CancellationToken.ThrowIfCancellationRequested();
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                if (line.Words.Count == 0)
                {
                    continue;
                }

                MutableNode p = b.Add(page, "p", ("class", "l"));
                if (line.Direction == PdfTextDirection.RightToLeft)
                {
                    p.SetAttribute("dir", "rtl");
                }

                bool first = true;
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    if (w.Text.Length == 0)
                    {
                        continue;
                    }

                    if (!first)
                    {
                        b.AddText(p, " ");
                    }

                    first = false;
                    PdfRectangle r = w.Bounds;
                    double height = Math.Max(r.Height, w.FontSize) * f;
                    string style = "left:" + CssFormat.Px(r.Left * f) + ";top:" + CssFormat.Px((pageTop - r.Top) * f) + ";font-size:" + CssFormat.Px(w.FontSize * f) + ";line-height:" + CssFormat.Px(height);
                    b.AddText(b.Add(p, "span", ("class", "w"), ("style", style)), w.Text);
                }
            }
        }

        foreach (PdfHtmlLink link in a.Links)
        {
            string? href = c.ResolveHref(link);
            if (href is null)
            {
                continue;
            }

            PdfRectangle r = link.Bounds;
            string style = "left:" + CssFormat.Px(r.Left * f) + ";top:" + CssFormat.Px((pageTop - r.Top) * f) + ";width:" + CssFormat.Px(r.Width * f) + ";height:" + CssFormat.Px(r.Height * f);
            MutableNode anchor = b.Add(page, "a", ("class", "lk"), ("href", href), ("style", style), ("aria-label", LinkLabel(a, r, href)));
            if (link.Href is not null)
            {
                anchor.SetAttribute("rel", "noopener noreferrer");
            }
        }

        return page;
    }

    private static string LinkLabel(PdfHtmlPageAnalysis a, PdfRectangle area, string href)
    {
        var words = new List<string>();
        foreach (PdfHtmlTextBlock block in a.Text.Blocks)
        {
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    double cx = (w.Bounds.Left + w.Bounds.Right) / 2;
                    double cy = (w.Bounds.Bottom + w.Bounds.Top) / 2;
                    if (cx >= area.Left && cx <= area.Right && cy >= area.Bottom && cy <= area.Top && w.Text.Length > 0)
                    {
                        words.Add(w.Text);
                    }
                }
            }
        }

        string label = string.Join(' ', words);
        if (label.Length == 0)
        {
            label = href;
        }

        return label.Length > 256 ? label[..256] : label;
    }

    private static void AddPicture(EmitContext c, MutableNode page, bool eager)
    {
        PdfHtmlPageAnalysis a = c.Analysis;
        double dpi = PageRasterizer.FitDpi(c.Options.RasterDpi, a.Width, a.Height, c.Options.MaxRasterPixels);
        if (dpi < c.Options.RasterDpi)
        {
            c.Report(PdfSeverity.Info, "raster-reduced", $"the page picture was drawn at {CssFormat.Num(dpi)} dpi instead of {CssFormat.Num(c.Options.RasterDpi)} to stay within {c.Options.MaxRasterPixels} pixels");
        }

        byte[] png;
        int w;
        int h;
        try
        {
            Image image = c.Document.RenderPage(a.PageIndex, dpi, c.CancellationToken);
            w = image.Width;
            h = image.Height;
            using var ms = new MemoryStream();
            image.Save(ms, PngFormat.Instance, cancellationToken: c.CancellationToken);
            png = ms.ToArray();
        }
        catch (ImageException ex)
        {
            c.Report(PdfSeverity.Error, "raster-failed", "the page picture could not be drawn: " + ex.Message);
            return;
        }

        string? url = c.Assets.Add("image/png", "png", png);
        if (url is null)
        {
            c.Report(PdfSeverity.Warning, "asset-limit", "the page picture was left out: the page has reached the asset limit");
            return;
        }

        MutableNode img = c.Builder.Add(page, "img", ("class", "bg"), ("src", url), ("alt", string.Empty),
            ("width", w.ToString(CultureInfo.InvariantCulture)), ("height", h.ToString(CultureInfo.InvariantCulture)), ("decoding", "async"));
        if (!eager)
        {
            img.SetAttribute("loading", "lazy");
        }
    }
}
