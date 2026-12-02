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
        ".page.lazy{content-visibility:auto}" +
        ".page{position:relative;overflow:hidden;margin:16px auto;background:#fff;isolation:isolate}" +
        ".page>img.bg{position:absolute;left:0;top:0;width:100%;height:100%;user-select:none}" +
        ".v,.f,.d{position:absolute;left:0;top:0}" +
        ".v{pointer-events:none}" +
        ".f{width:100%;height:100%}" +
        ".d{width:0;height:0}" +
        ".page p.l{margin:0;padding:0}" +
        ".page span.w{position:absolute;white-space:pre;color:transparent;font-family:sans-serif;transform-origin:0 0}" +
        ".page span.w::selection{background:rgba(51,144,255,.35)}" +
        ".page a.lk{position:absolute;display:block}" + FixedTextRenderer.Css;

    /// <summary>Turns glyph runs into text. Replaced by the text and font code when it is installed.</summary>
    internal static readonly IFixedTextRenderer TextRenderer = new FixedTextRenderer();

    internal override MutableNode Emit(EmitContext c)
    {
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
        double f = PxPerPt * c.Options.Zoom;
        string n = (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        string size = "width:" + CssFormat.Px(a.Width * f) + ";height:" + CssFormat.Px(a.Height * f);
        MutableNode page = b.Element("section", ("id", "page-" + n), ("class", c.Options.LazyPages ? "page lazy" : "page"), ("data-page", n), ("data-page-no", n),
            ("style", c.Options.LazyPages ? size + ";contain-intrinsic-size:" + CssFormat.Px(a.Width * f) + " " + CssFormat.Px(a.Height * f) : size));

        bool composed = ComposePage(c, page, f);

        double pageTop = a.Height;
        if (!composed || TextRenderer is OutlineTextRenderer)
        {
            AddWordOverlay(c, page, f);
        }

        AddLinks(c, page, f);
        return page;
    }

    private static bool ComposePage(EmitContext c, MutableNode page, double f)
    {
        PdfHtmlPageAnalysis a = c.Analysis;
        PdfDisplayList list;
        try
        {
            list = a.DisplayList;
        }
        catch (Exception ex) when (ex is PdfLimitException or PdfFormatException)
        {
            c.Report(PdfSeverity.Warning, "raster-fallback", "the whole page is a picture: its content could not be interpreted (" + ex.Message + ")");
            AddPicture(c, page, a.PageIndex == 0);
            return false;
        }

        var state = new FixedPageState(c, f);
        var defs = c.Builder.Document.CreateElement("svg", RecursiveAI.OneHtml.ElementNamespace.Svg);
        defs.SetAttribute("class", "d");
        defs.SetAttribute("aria-hidden", "true");
        page.AppendChild(defs);
        var tc = new FixedTextContext(c, f);
        var composer = new FixedComposer(state, c.Builder, page, TextRenderer, tc);
        list.Replay(composer);
        composer.Complete();
        MutableNode? tail = TextRenderer.Finish(tc);
        if (tail is not null)
        {
            page.AppendChild(tail.Value);
        }

        state.ReportFallbacks();
        if (state.Css.Length > 0 || state.Defs.Length > 0)
        {
            defs.SetInnerHtml((state.Css.Length > 0 ? "<style>" + state.Css + "</style>" : string.Empty) + (state.Defs.Length > 0 ? "<defs>" + state.Defs + "</defs>" : string.Empty));
        }

        return true;
    }

    private static void AddWordOverlay(EmitContext c, MutableNode page, double f)
    {
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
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

    }

    private static void AddLinks(EmitContext c, MutableNode page, double f)
    {
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
        double pageTop = a.Height;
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
