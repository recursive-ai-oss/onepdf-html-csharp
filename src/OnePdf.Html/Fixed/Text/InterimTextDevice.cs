using System.Globalization;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>Hands every glyph run of a page to the text renderer in painting order and appends what it returns to the page.</summary>
internal sealed class InterimTextDevice : PdfDevice
{
    private readonly IFixedTextRenderer _renderer;
    private readonly FixedTextContext _context;
    private readonly MutableNode _page;
    private int _skip;

    internal InterimTextDevice(IFixedTextRenderer renderer, FixedTextContext context, MutableNode page)
    {
        _renderer = renderer;
        _context = context;
        _page = page;
    }

    public override void BeginSoftMask(in PdfSoftMaskInfo mask, in PdfGraphicsState state) => _skip++;

    public override void EndSoftMask() => _skip = Math.Max(0, _skip - 1);

    public override void BeginType3Glyph(in PdfType3GlyphInfo glyph, in PdfGraphicsState state) => _skip++;

    public override void EndType3Glyph() => _skip = Math.Max(0, _skip - 1);

    public override void ShowGlyphRun(in PdfGlyphRun run, in PdfGraphicsState state)
    {
        if (_skip > 0)
        {
            return;
        }

        PdfColor c = state.FillColor;
        string? css = c.Space.Kind == PdfColorSpaceKind.Pattern ? null : Css(c, state.FillAlpha);
        bool visible = run.RenderMode == PdfTextRenderMode.Fill && css is not null && run.Font?.GetName("Subtype") != "Type3";
        FixedTextResult r = _renderer.Render(_context, run, state, css, visible);
        if (r.Node is { } node)
        {
            _page.AppendChild(node);
        }
    }

    private static string Css(PdfColor c, double alpha)
    {
        double r, g, b;
        switch (c.Space.Kind)
        {
            case PdfColorSpaceKind.DeviceGray:
                r = g = b = c.C0;
                break;
            case PdfColorSpaceKind.DeviceCmyk:
                r = (1 - c.C0) * (1 - c.C3);
                g = (1 - c.C1) * (1 - c.C3);
                b = (1 - c.C2) * (1 - c.C3);
                break;
            default:
                r = c.C0;
                g = c.C1;
                b = c.C2;
                break;
        }

        static int B(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
        string rgb = "rgb(" + B(r).ToString(CultureInfo.InvariantCulture) + "," + B(g).ToString(CultureInfo.InvariantCulture) + "," + B(b).ToString(CultureInfo.InvariantCulture);
        return alpha < 0.999 ? rgb + "," + CssFormat.Num(alpha) + ")" : rgb + ")";
    }
}
