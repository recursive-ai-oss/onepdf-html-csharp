using System.Globalization;
using System.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// The fixed-layout page composer: a device that replays a page's display list and writes it in painting order. Vector content becomes SVG
/// layers, text goes through <see cref="IFixedTextRenderer"/>, and clips, transparency groups and soft masks wrap whatever they enclose.
/// A clip or group is written as an SVG <c>g</c> while only vector content lies inside it, and as an absolutely positioned <c>div</c> as soon as
/// text must go inside it, so the markup stays small on pages without text under clips.
/// </summary>
internal sealed partial class FixedComposer : PdfDevice
{
    private const int MaxElementsPerPage = 400_000;

    private readonly FixedPageState _s;
    private readonly HtmlBuilder _b;
    private readonly IFixedTextRenderer? _text;
    private readonly FixedTextContext? _textContext;
    private readonly PdfMatrix _out;
    private readonly string? _colorOverride;
    private readonly bool _isCell;
    private readonly Dictionary<int, string> _masks = [];
    private readonly Stack<Canvas> _canvases = new();
    private Canvas _cv;
    private int _type3Depth;
    private readonly StringBuilder _textClip = new();
    private bool _textClipUsed;

    /// <summary>The composer of a page: text and images go through the page's nodes, and layers are appended to <paramref name="page"/>.</summary>
    internal FixedComposer(FixedPageState state, HtmlBuilder builder, MutableNode page, IFixedTextRenderer text, FixedTextContext textContext)
    {
        _s = state;
        _b = builder;
        _text = text;
        _textContext = textContext;
        _out = new PdfMatrix(state.PxPerPt, 0, 0, state.PxPerPt, 0, 0);
        _cv = new Canvas(page, forceSvg: false);
    }

    /// <summary>A composer that writes only SVG markup, for pattern cells: coordinates leave through <paramref name="outMatrix"/>.</summary>
    private FixedComposer(FixedPageState state, HtmlBuilder builder, PdfMatrix outMatrix, string? colorOverride)
    {
        _s = state;
        _b = builder;
        _out = outMatrix;
        _isCell = true;
        _colorOverride = colorOverride;
        _cv = new Canvas(null, forceSvg: true);
    }

    private sealed class Frame
    {
        internal string? ClipId;
        internal double Opacity = 1;
        internal string? Blend;
        internal string? MaskId;
        internal bool Isolate;
        internal bool Noop;
        internal bool Ephemeral;
        internal bool Div;
        internal bool Written;
        internal MutableNode? Parent;
        internal string? EphemeralKey;
    }

    private sealed class Canvas
    {
        internal Canvas(MutableNode? container, bool forceSvg)
        {
            Container = container;
            ForceSvg = forceSvg;
        }

        internal readonly StringBuilder Seg = new();
        internal readonly List<Frame> Frames = [];
        internal bool SegActive;
        internal readonly bool ForceSvg;
        internal MutableNode? Container;
    }

    // ---- frames ----------------------------------------------------------------------------------------------------------------------

    private void Push(Frame f)
    {
        _cv.Frames.Add(f);
        if (!f.Noop && _cv.SegActive)
        {
            WriteOpen(f);
        }
    }

    private void Pop()
    {
        if (_cv.Frames.Count == 0)
        {
            return;
        }

        Frame f = _cv.Frames[^1];
        if (f.Div)
        {
            FlushSeg();
            _cv.Container = f.Parent;
        }
        else if (f.Written)
        {
            _cv.Seg.Append("</g>");
            f.Written = false;
        }

        _cv.Frames.RemoveAt(_cv.Frames.Count - 1);
    }

    private void WriteOpen(Frame f)
    {
        StringBuilder sb = _cv.Seg;
        sb.Append("<g");
        if (f.ClipId is not null)
        {
            sb.Append(" clip-path=\"url(#").Append(f.ClipId).Append(")\"");
        }

        if (f.MaskId is not null)
        {
            sb.Append(" mask=\"url(#").Append(f.MaskId).Append(")\"");
        }

        if (f.Opacity < 0.9995)
        {
            sb.Append(" opacity=\"");
            FixedColors.AppendNum(sb, f.Opacity, 3);
            sb.Append('"');
        }

        if (f.Blend is not null || f.Isolate)
        {
            sb.Append(" style=\"");
            if (f.Blend is not null)
            {
                sb.Append("mix-blend-mode:").Append(f.Blend).Append(';');
            }

            if (f.Isolate)
            {
                sb.Append("isolation:isolate;");
            }

            sb.Append('"');
        }

        sb.Append('>');
        f.Written = true;
    }

    private static string DivStyle(Frame f)
    {
        var sb = new StringBuilder();
        if (f.ClipId is not null)
        {
            sb.Append("clip-path:url(#").Append(f.ClipId).Append(");");
        }

        if (f.MaskId is not null)
        {
            sb.Append("mask:url(#").Append(f.MaskId).Append(");");
        }

        if (f.Opacity < 0.9995)
        {
            sb.Append("opacity:");
            FixedColors.AppendNum(sb, f.Opacity, 3);
            sb.Append(';');
        }

        if (f.Blend is not null)
        {
            sb.Append("mix-blend-mode:").Append(f.Blend).Append(';');
        }

        if (f.Isolate)
        {
            sb.Append("isolation:isolate;");
        }

        return sb.ToString();
    }

    /// <summary>Opens the SVG segment and the <c>g</c> elements of the frames that are not <c>div</c>s yet.</summary>
    private void EnsureSeg()
    {
        if (_cv.SegActive)
        {
            return;
        }

        _cv.SegActive = true;
        foreach (Frame f in _cv.Frames)
        {
            if (!f.Noop && !f.Div)
            {
                WriteOpen(f);
            }
        }
    }

    /// <summary>Ends the open SVG segment: its <c>g</c> elements are closed and the segment becomes one <c>svg</c> layer of the page.</summary>
    private void FlushSeg()
    {
        if (!_cv.SegActive)
        {
            return;
        }

        for (int i = _cv.Frames.Count - 1; i >= 0; i--)
        {
            Frame f = _cv.Frames[i];
            if (f.Written)
            {
                _cv.Seg.Append("</g>");
                f.Written = false;
            }
        }

        _cv.SegActive = false;
        if (_cv.ForceSvg || _cv.Container is null)
        {
            return;
        }

        MutableNode svg = _b.Document.CreateElement("svg", RecursiveAI.OneHtml.ElementNamespace.Svg);
        svg.SetAttribute("class", "v");
        svg.SetAttribute("width", CssFormat.Num(_s.WidthPx));
        svg.SetAttribute("height", CssFormat.Num(_s.HeightPx));
        svg.SetAttribute("viewBox", "0 0 " + CssFormat.Num(_s.WidthPx) + " " + CssFormat.Num(_s.HeightPx));
        svg.SetInnerHtml(_cv.Seg.ToString());
        _cv.Seg.Clear();
        _cv.Container.Value.AppendChild(svg);
    }

    /// <summary>Turns the open <c>g</c> frames into <c>div</c>s so that an HTML node can go inside them.</summary>
    private void Materialize()
    {
        if (_cv.ForceSvg || _cv.Container is null)
        {
            return;
        }

        FlushSeg();
        foreach (Frame f in _cv.Frames)
        {
            if (f.Noop || f.Div)
            {
                continue;
            }

            MutableNode div = _b.Element("div", ("class", "f"));
            string style = DivStyle(f);
            if (style.Length > 0)
            {
                div.SetAttribute("style", style);
            }

            f.Parent = _cv.Container;
            _cv.Container.Value.AppendChild(div);
            _cv.Container = div;
            f.Div = true;
        }
    }

    /// <summary>Adds a node the text renderer made, at the current place of the painting order.</summary>
    private void AppendNode(MutableNode node)
    {
        Materialize();
        FlushSeg();
        _cv.Container!.Value.AppendChild(node);
    }

    // ---- per-operation state: soft mask and blend mode ------------------------------------------------------------------------------------

    private void ClosePending()
    {
        while (_cv.Frames.Count > 0 && _cv.Frames[^1].Ephemeral)
        {
            Pop();
        }
    }

    /// <summary>Wraps the next drawing in a frame for the state's soft mask and blend mode, replacing the previous such frame when they differ.</summary>
    private bool _overprintNoted;
    private bool _knockoutNoted;

    private void ApplyOpState(in PdfGraphicsState st)
    {
        if (!_overprintNoted && (st.FillOverprint || st.StrokeOverprint))
        {
            // A browser composites by alpha and blend mode only; overprint (ISO 32000-2 8.6.7) needs separations.
            _overprintNoted = true;
            _s.Emit.Report(PdfSeverity.Info, "overprint", "overprint is not shown: content is painted as if it knocked out what is below");
        }

        string? mask = null;
        if (st.SoftMaskId != 0)
        {
            _masks.TryGetValue(st.SoftMaskId, out mask);
        }

        string? blend = BlendCss(st.BlendMode);
        string key = mask is null && blend is null ? string.Empty : (mask ?? "-") + "|" + (blend ?? "-");
        Frame? top = _cv.Frames.Count > 0 && _cv.Frames[^1].Ephemeral ? _cv.Frames[^1] : null;
        if (top is not null && top.EphemeralKey == key)
        {
            return;
        }

        if (top is not null)
        {
            Pop();
        }

        if (key.Length > 0)
        {
            Push(new Frame { Ephemeral = true, EphemeralKey = key, MaskId = mask, Blend = blend });
        }
    }

    private static string? BlendCss(string name) => name switch
    {
        "Multiply" => "multiply",
        "Screen" => "screen",
        "Overlay" => "overlay",
        "Darken" => "darken",
        "Lighten" => "lighten",
        "ColorDodge" => "color-dodge",
        "ColorBurn" => "color-burn",
        "HardLight" => "hard-light",
        "SoftLight" => "soft-light",
        "Difference" => "difference",
        "Exclusion" => "exclusion",
        "Hue" => "hue",
        "Saturation" => "saturation",
        "Color" => "color",
        "Luminosity" => "luminosity",
        _ => null,
    };

    // ---- clips and groups ---------------------------------------------------------------------------------------------------------------

    public override void PushClip(in PdfPath path, bool evenOdd, in PdfGraphicsState state)
    {
        ClosePending();
        PdfMatrix m = state.Ctm.Then(_out);
        if (!m.IsFinite)
        {
            Push(new Frame { Noop = true });
            return;
        }

        if (path.IsEmpty)
        {
            // An empty clip path clips everything away (ISO 32000-2 8.5.4).
            Push(new Frame { ClipId = EmptyClip() });
            return;
        }

        if (!_cv.ForceSvg && CoversPage(path, m))
        {
            Push(new Frame { Noop = true });
            return;
        }

        var sb = new StringBuilder();
        AppendPath(sb, path, m, 2);
        Push(new Frame { ClipId = ClipDef(sb.ToString(), evenOdd) });
    }

    public override void PushTextClip(in PdfGraphicsState state)
    {
        ClosePending();
        string d = _textClipUsed ? _textClip.ToString() : string.Empty;
        _textClip.Clear();
        _textClipUsed = false;
        Push(new Frame { ClipId = d.Length == 0 ? EmptyClip() : ClipDef(d, false) });
    }

    public override void PopClip()
    {
        ClosePending();
        Pop();
    }

    private string EmptyClip() => ClipDef("M0 0", false);

    private string ClipDef(string d, bool evenOdd)
    {
        string key = "c|" + (evenOdd ? "e|" : "n|") + d;
        if (_s.TryGetDef(key, out string? id))
        {
            return id;
        }

        id = _s.NewId('c');
        _s.AddDef(key, id);
        _s.Defs.Append("<clipPath id=\"").Append(id).Append("\"><path d=\"").Append(d).Append('"');
        if (evenOdd)
        {
            _s.Defs.Append(" clip-rule=\"evenodd\"");
        }

        _s.Defs.Append("/></clipPath>");
        return id;
    }

    /// <summary>Whether a clip is a rectangle that contains the whole page, which clips nothing.</summary>
    private bool CoversPage(in PdfPath path, in PdfMatrix m)
    {
        ReadOnlySpan<byte> verbs = path.VerbBytes.Span;
        ReadOnlySpan<double> p = path.Points.Span;
        int points = 0;
        foreach (byte v in verbs)
        {
            if (v == (byte)PdfPathVerb.Curve)
            {
                return false;
            }

            if (v is (byte)PdfPathVerb.Move or (byte)PdfPathVerb.Line)
            {
                points++;
            }
        }

        if (points is < 4 or > 5 || p.Length < 8)
        {
            return false;
        }

        double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
        for (int i = 0; i + 1 < p.Length; i += 2)
        {
            (double x, double y) = m.Transform(p[i], p[i + 1]);
            l = Math.Min(l, x);
            r = Math.Max(r, x);
            t = Math.Min(t, y);
            b = Math.Max(b, y);
        }

        // A rectangle has every corner on the box of its corners.
        for (int i = 0; i + 1 < p.Length; i += 2)
        {
            (double x, double y) = m.Transform(p[i], p[i + 1]);
            if ((Math.Abs(x - l) > 0.01 && Math.Abs(x - r) > 0.01) || (Math.Abs(y - t) > 0.01 && Math.Abs(y - b) > 0.01))
            {
                return false;
            }
        }

        return l <= 0.5 && t <= 0.5 && r >= _s.WidthPx - 0.5 && b >= _s.HeightPx - 0.5;
    }

    public override void BeginGroup(in PdfGroupInfo group, in PdfGraphicsState state)
    {
        ClosePending();
        if (group.Knockout && !_knockoutNoted)
        {
            // CSS and SVG groups are never knockout (ISO 32000-2 11.4.6); the elements are composited one over the other.
            _knockoutNoted = true;
            _s.Emit.Report(PdfSeverity.Info, "knockout-group", "a knockout transparency group is drawn as an ordinary group");
        }

        string? blend = BlendCss(state.BlendMode);
        string? mask = null;
        if (state.SoftMaskId != 0)
        {
            _masks.TryGetValue(state.SoftMaskId, out mask);
        }

        double alpha = state.FillAlpha;
        if (alpha >= 0.9995 && blend is null && mask is null)
        {
            Push(new Frame { Noop = true });
            return;
        }

        Push(new Frame { Opacity = alpha, Blend = blend, MaskId = mask, Isolate = true });
    }

    public override void EndGroup()
    {
        ClosePending();
        Pop();
    }

    public override void BeginSoftMask(in PdfSoftMaskInfo mask, in PdfGraphicsState state)
    {
        ClosePending();
        _canvases.Push(_cv);
        _cv = new Canvas(null, forceSvg: true);
        _maskStack.Push((mask.Id, mask.Luminosity, mask.TransferTable));
    }

    private readonly Stack<(int Id, bool Luminosity, byte[]? Transfer)> _maskStack = new();

    public override void EndSoftMask()
    {
        if (_maskStack.Count == 0 || _canvases.Count == 0)
        {
            return;
        }

        ClosePending();
        while (_cv.Frames.Count > 0)
        {
            Pop();
        }

        (int id, bool luminosity, byte[]? transfer) = _maskStack.Pop();
        string content = _cv.Seg.ToString();
        _cv = _canvases.Pop();
        string name = _s.NewId('m');
        if (transfer is { Length: 256 })
        {
            content = WrapTransfer(content, transfer, luminosity);
        }

        _s.Defs.Append("<mask id=\"").Append(name).Append("\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"");
        FixedColors.AppendNum(_s.Defs, _s.WidthPx);
        _s.Defs.Append("\" height=\"");
        FixedColors.AppendNum(_s.Defs, _s.HeightPx);
        _s.Defs.Append("\" style=\"mask-type:").Append(luminosity ? "luminance" : "alpha").Append("\">").Append(content).Append("</mask>");
        _masks[id] = name;
    }

    /// <summary>
    /// Applies a soft mask's transfer function (ISO 32000-2 11.6.5.2) with an SVG filter: the mask value (luminosity or
    /// alpha) goes through a 33-point table, which is linear between points like the function's own sampling.
    /// </summary>
    private string WrapTransfer(string content, byte[] table, bool luminosity)
    {
        string id = _s.NewId('t');
        var values = new StringBuilder();
        for (int i = 0; i <= 32; i++)
        {
            if (i > 0)
            {
                values.Append(' ');
            }

            FixedColors.AppendNum(values, table[Math.Min(255, i * 8)] / 255.0, 3);
        }

        string v = values.ToString();
        _s.Defs.Append("<filter id=\"").Append(id).Append("\" x=\"0\" y=\"0\" width=\"100%\" height=\"100%\" color-interpolation-filters=\"sRGB\">");
        if (luminosity)
        {
            _s.Defs.Append("<feColorMatrix type=\"matrix\" values=\"0.2125 0.7154 0.0721 0 0 0.2125 0.7154 0.0721 0 0 0.2125 0.7154 0.0721 0 0 0 0 0 1 0\"/>");
            _s.Defs.Append("<feComponentTransfer><feFuncR type=\"table\" tableValues=\"").Append(v).Append("\"/><feFuncG type=\"table\" tableValues=\"").Append(v).Append("\"/><feFuncB type=\"table\" tableValues=\"").Append(v).Append("\"/></feComponentTransfer>");
        }
        else
        {
            _s.Defs.Append("<feComponentTransfer><feFuncA type=\"table\" tableValues=\"").Append(v).Append("\"/></feComponentTransfer>");
        }

        _s.Defs.Append("</filter>");
        return "<g filter=\"url(#" + id + ")\">" + content + "</g>";
    }

    public override void BeginType3Glyph(in PdfType3GlyphInfo glyph, in PdfGraphicsState state) => _type3Depth++;

    public override void EndType3Glyph()
    {
        if (_type3Depth > 0)
        {
            _type3Depth--;
        }
    }

    // ---- completion -----------------------------------------------------------------------------------------------------------------

    /// <summary>Closes everything still open (a damaged page may leave frames behind) and writes the last layer.</summary>
    internal void Complete()
    {
        while (_canvases.Count > 0)
        {
            while (_cv.Frames.Count > 0)
            {
                Pop();
            }

            _cv = _canvases.Pop();
        }

        while (_cv.Frames.Count > 0)
        {
            Pop();
        }

        FlushSeg();
    }

    /// <summary>The markup of a capture composer once its content is complete.</summary>
    private string Captured()
    {
        while (_cv.Frames.Count > 0)
        {
            Pop();
        }

        return _cv.Seg.ToString();
    }

    private static string N(double v, int decimals = 2) => FixedColors.Num(v, decimals);

    private static string Matrix(in PdfMatrix m, int decimals = 4)
    {
        var sb = new StringBuilder("matrix(");
        FixedColors.AppendNum(sb, m.A, 6);
        sb.Append(' ');
        FixedColors.AppendNum(sb, m.B, 6);
        sb.Append(' ');
        FixedColors.AppendNum(sb, m.C, 6);
        sb.Append(' ');
        FixedColors.AppendNum(sb, m.D, 6);
        sb.Append(' ');
        FixedColors.AppendNum(sb, m.E, decimals);
        sb.Append(' ');
        FixedColors.AppendNum(sb, m.F, decimals);
        sb.Append(')');
        return sb.ToString();
    }

    internal static string InvariantInt(int v) => v.ToString(CultureInfo.InvariantCulture);
}
