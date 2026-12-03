using System.Globalization;
using System.Text;

namespace OnePdf.Html;

internal sealed partial class FixedComposer
{
    private const int MaxGradientSamples = 128;

    private bool _elementLimitReported;

    // ---- paths ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes a path as compact SVG path data: a command letter only when it changes, no separator where the next number starts with a sign or a
    /// second point, and horizontal and vertical lines as <c>H</c> and <c>V</c>. Coordinates are rounded to <paramref name="decimals"/> decimals.
    /// </summary>
    private static void AppendPath(StringBuilder sb, in PdfPath path, in PdfMatrix m, int decimals)
    {
        ReadOnlySpan<byte> verbs = path.VerbBytes.Span;
        ReadOnlySpan<double> pts = path.Points.Span;
        double scale = Math.Pow(10, decimals);
        int pi = 0;
        char last = ' ';
        bool afterNumber = false;
        bool lastHadDot = false;
        double curX = double.NaN, curY = double.NaN;

        void Cmd(char c)
        {
            // A repeated command letter can be left out, except M (a second pair after M means a line) and Z (it takes no numbers).
            bool same = (c == last && c is 'L' or 'C' or 'H' or 'V') || (c == 'L' && last == 'M');
            if (!same)
            {
                sb.Append(c);
                afterNumber = false;
            }

            last = c;
        }

        void Number(double v)
        {
            int start = sb.Length;
            sb.Append(' ');
            FixedColors.AppendNum(sb, v, decimals);
            // The separator is needed unless the number starts with a minus sign, or with a point after a number that already has one.
            char first = sb[start + 1];
            bool drop = !afterNumber || first == '-' || (first == '.' && lastHadDot);
            if (drop)
            {
                sb.Remove(start, 1);
            }

            afterNumber = true;
            lastHadDot = false;
            for (int i = start; i < sb.Length; i++)
            {
                if (sb[i] == '.')
                {
                    lastHadDot = true;
                }
            }
        }

        double Round(double v) => Math.Round(v * scale, MidpointRounding.AwayFromZero) / scale;

        foreach (byte v in verbs)
        {
            switch ((PdfPathVerb)v)
            {
                case PdfPathVerb.Move:
                    if (pi + 1 >= pts.Length)
                    {
                        return;
                    }

                    {
                        (double x, double y) = m.Transform(pts[pi], pts[pi + 1]);
                        Cmd('M');
                        Number(x);
                        Number(y);
                        curX = Round(x);
                        curY = Round(y);
                        pi += 2;
                    }

                    break;
                case PdfPathVerb.Line:
                    if (pi + 1 >= pts.Length)
                    {
                        return;
                    }

                    {
                        (double x, double y) = m.Transform(pts[pi], pts[pi + 1]);
                        double rx = Round(x), ry = Round(y);
                        if (ry == curY && rx != curX)
                        {
                            Cmd('H');
                            Number(x);
                        }
                        else if (rx == curX && ry != curY)
                        {
                            Cmd('V');
                            Number(y);
                        }
                        else
                        {
                            Cmd('L');
                            Number(x);
                            Number(y);
                        }

                        curX = rx;
                        curY = ry;
                        pi += 2;
                    }

                    break;
                case PdfPathVerb.Curve:
                    if (pi + 5 >= pts.Length)
                    {
                        return;
                    }

                    {
                        Cmd('C');
                        for (int j = 0; j < 3; j++)
                        {
                            (double x, double y) = m.Transform(pts[pi], pts[pi + 1]);
                            Number(x);
                            Number(y);
                            if (j == 2)
                            {
                                curX = Round(x);
                                curY = Round(y);
                            }

                            pi += 2;
                        }
                    }

                    break;
                case PdfPathVerb.Close:
                    Cmd('Z');
                    break;
            }
        }
    }

    private static void Point(StringBuilder sb, in PdfMatrix m, double x, double y, int decimals)
    {
        (double px, double py) = m.Transform(x, y);
        FixedColors.AppendNum(sb, px, decimals);
        sb.Append(' ');
        FixedColors.AppendNum(sb, py, decimals);
    }

    private static PdfBounds PathBounds(in PdfPath path, in PdfMatrix m)
    {
        PdfBounds b = path.ControlBounds();
        return m.TransformBounds(b);
    }

    /// <summary>A uniform scale with a rotation or flip: the path can be written in output space and strokes keep their width.</summary>
    private static bool IsUniform(in PdfMatrix m, out double scale)
    {
        double sx = Math.Sqrt((m.A * m.A) + (m.B * m.B));
        double sy = Math.Sqrt((m.C * m.C) + (m.D * m.D));
        scale = (sx + sy) / 2;
        double dot = (m.A * m.C) + (m.B * m.D);
        return scale > 0 && Math.Abs(sx - sy) <= 1e-3 * scale && Math.Abs(dot) <= 1e-3 * sx * sy;
    }

    private static bool Invert(in PdfMatrix m, out PdfMatrix inv)
    {
        double det = m.Determinant;
        if (!(Math.Abs(det) > 1e-12) || !double.IsFinite(det))
        {
            inv = PdfMatrix.Identity;
            return false;
        }

        double a = m.D / det;
        double b = -m.B / det;
        double c = -m.C / det;
        double d = m.A / det;
        inv = new PdfMatrix(a, b, c, d, -((m.E * a) + (m.F * c)), -((m.E * b) + (m.F * d)));
        return true;
    }

    // ---- fill and stroke ------------------------------------------------------------------------------------------------------------

    public override void FillPath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => EmitPath(path, evenOdd, state, true, false);

    public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => EmitPath(path, false, state, false, true);

    public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => EmitPath(path, evenOdd, state, true, true);

    private bool CountElement()
    {
        if (++_s.Elements <= MaxElementsPerPage)
        {
            return true;
        }

        if (!_elementLimitReported)
        {
            _elementLimitReported = true;
            _s.Emit.Report(PdfSeverity.Warning, "element-limit", $"the page has more than {MaxElementsPerPage} drawing operations; the rest were left out");
        }

        return false;
    }

    private void EmitPath(in PdfPath path, bool evenOdd, in PdfGraphicsState st, bool fill, bool stroke)
    {
        if (path.IsEmpty || !CountElement())
        {
            return;
        }

        PdfMatrix m = st.Ctm.Then(_out);
        if (!m.IsFinite)
        {
            return;
        }

        bool uniform = IsUniform(m, out double scale);
        PdfMatrix elementT = uniform ? PdfMatrix.Identity : m;
        if (stroke && st.LineWidth * scale <= 0 && st.LineWidth > 0)
        {
            return;
        }

        ApplyOpState(st);

        double fillAlpha = st.FillAlpha;
        double strokeAlpha = st.StrokeAlpha;
        bool groupAlpha = fill && stroke && fillAlpha < 0.9995 && Math.Abs(fillAlpha - strokeAlpha) < 0.0005 && _colorOverride is null;
        string fillPaint = "none";
        string strokePaint = "none";
        string? clipD = null;
        string? fail = null;
        if (fill && !TryPaint(st.FillColor, elementT, out fillPaint, out clipD, out fail))
        {
            RasterFallback(PathBounds(path, m), fail!);
            return;
        }

        if (stroke)
        {
            string? clip2;
            if (!TryPaint(st.StrokeColor, elementT, out strokePaint, out clip2, out fail))
            {
                RasterFallback(PathBounds(path, m).Inflate((st.LineWidth * scale) + 1), fail!);
                return;
            }

            clipD ??= clip2;
        }

        var decl = new StringBuilder();
        if (fill)
        {
            decl.Append("fill:").Append(fillPaint);
            if (!groupAlpha && fillAlpha < 0.9995)
            {
                decl.Append(";fill-opacity:");
                FixedColors.AppendNum(decl, fillAlpha, 3);
            }

            if (evenOdd)
            {
                decl.Append(";fill-rule:evenodd");
            }
        }
        else
        {
            decl.Append("fill:none");
        }

        if (stroke)
        {
            // Lines thinner than a device pixel are drawn one pixel wide, as PDF viewers do (ISO 32000-2 8.4.3.2: a zero width is the thinnest line).
            double width = Math.Max(st.LineWidth * scale, 1);

            decl.Append(";stroke:").Append(strokePaint).Append(";stroke-width:");
            FixedColors.AppendNum(decl, width, 3);
            if (!groupAlpha && strokeAlpha < 0.9995)
            {
                decl.Append(";stroke-opacity:");
                FixedColors.AppendNum(decl, strokeAlpha, 3);
            }

            if (st.LineCap == 1)
            {
                decl.Append(";stroke-linecap:round");
            }
            else if (st.LineCap == 2)
            {
                decl.Append(";stroke-linecap:square");
            }

            if (st.LineJoin == 1)
            {
                decl.Append(";stroke-linejoin:round");
            }
            else if (st.LineJoin == 2)
            {
                decl.Append(";stroke-linejoin:bevel");
            }
            else if (Math.Abs(st.MiterLimit - 4) > 1e-9 && st.MiterLimit >= 1)
            {
                decl.Append(";stroke-miterlimit:");
                FixedColors.AppendNum(decl, st.MiterLimit, 3);
            }

            AppendDash(decl, st, scale);
        }

        string cls = _s.StyleClass(decl.ToString());
        if (clipD is not null)
        {
            Push(new Frame { ClipId = ClipDef(clipD, false) });
        }

        if (groupAlpha)
        {
            Push(new Frame { Opacity = fillAlpha });
        }

        EnsureSeg();
        StringBuilder sb = _cv.Seg;
        sb.Append("<path class=\"").Append(cls).Append("\" d=\"");
        if (uniform)
        {
            AppendPath(sb, path, m, 2);
            sb.Append('"');
        }
        else
        {
            AppendPath(sb, path, PdfMatrix.Identity, 4);
            sb.Append("\" transform=\"").Append(Matrix(m)).Append('"');
        }

        sb.Append("/>");
        if (groupAlpha)
        {
            Pop();
        }

        if (clipD is not null)
        {
            Pop();
        }
    }

    private static void AppendDash(StringBuilder decl, in PdfGraphicsState st, double scale)
    {
        ReadOnlySpan<double> dash = st.Dash.Span;
        if (dash.Length == 0)
        {
            return;
        }

        double sum = 0;
        foreach (double d in dash)
        {
            if (!(d >= 0) || !double.IsFinite(d))
            {
                return;
            }

            sum += d;
        }

        if (sum <= 0)
        {
            return;
        }

        decl.Append(";stroke-dasharray:");
        for (int i = 0; i < dash.Length; i++)
        {
            if (i > 0)
            {
                decl.Append(' ');
            }

            FixedColors.AppendNum(decl, dash[i] * scale, 3);
        }

        if (st.DashPhase != 0)
        {
            decl.Append(";stroke-dashoffset:");
            FixedColors.AppendNum(decl, st.DashPhase * scale, 3);
        }
    }

    // ---- paints ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The SVG paint for a colour: a hex colour, or a reference to a gradient or tiling pattern definition. <paramref name="clipD"/> is a clip
    /// (output space) a gradient needs when it does not extend; <paramref name="fail"/> says why the colour can't be written as SVG.
    /// </summary>
    private bool TryPaint(in PdfColor color, in PdfMatrix elementT, out string paint, out string? clipD, out string? fail)
    {
        clipD = null;
        fail = null;
        if (_colorOverride is not null)
        {
            paint = _colorOverride;
            return true;
        }

        switch (color.Pattern)
        {
            case null:
                paint = FixedColors.HexColor(FixedColors.ToRgb(color));
                return true;
            case PdfShadingPattern sp:
                {
                    NotePatternState(sp);
                    PdfMatrix toPx = sp.Matrix.Then(_out);
                    string? id = GradientDef(sp.Shading, toPx, elementT, out clipD, out fail);
                    paint = id is null ? "none" : "url(#" + id + ")";
                    return id is not null;
                }

            case PdfTilingPattern tp:
                {
                    string? id = TilingDef(tp, color, elementT, out fail);
                    paint = id is null ? "none" : "url(#" + id + ")";
                    return id is not null;
                }

            default:
                paint = "none";
                fail = "unknown pattern type";
                return false;
        }
    }

    /// <summary>
    /// A shading pattern's <c>/ExtGState</c> (ISO 32000-2 8.7.4.3: alpha, blend mode, soft mask the shading is painted with) is not applied, which is
    /// also what the reference render does. Reported once per page.
    /// </summary>
    private void NotePatternState(PdfShadingPattern p)
    {
        if (_s.PatternStateNoted || !p.Dictionary.ContainsKey("ExtGState"))
        {
            return;
        }

        _s.PatternStateNoted = true;
        _s.Emit.Report(PdfSeverity.Info, "pattern-extgstate", "a shading pattern's graphics state (/ExtGState) is not applied, as in the reference render");
    }

    private string? TilingDef(PdfTilingPattern p, in PdfColor color, in PdfMatrix elementT, out string? fail)
    {
        fail = null;
        PdfDisplayList? cell = p.Cell;
        double xs = Math.Abs(p.XStep);
        double ys = Math.Abs(p.YStep);
        if (cell is null || !(xs > 0) || !(ys > 0) || !double.IsFinite(xs) || !double.IsFinite(ys))
        {
            fail = "tiling pattern without a usable cell";
            return null;
        }

        PdfBounds bb = p.BBox;
        if (bb.Width > xs + 1e-6 || bb.Height > ys + 1e-6)
        {
            fail = "tiling pattern whose cells overlap";
            return null;
        }

        PdfMatrix toPx = p.Matrix.Then(_out);
        if (!Invert(elementT, out PdfMatrix inv))
        {
            fail = "degenerate element transform";
            return null;
        }

        // Tile space is pattern space shifted so the bounding box starts at the tile origin.
        PdfMatrix patternTransform = PdfMatrix.Translation(bb.Left, bb.Bottom).Then(toPx).Then(inv);
        string? tint = null;
        if (!p.IsColored)
        {
            PdfColorSpace? b = color.Space.PatternBase;
            tint = b is null ? "#000" : FixedColors.HexColor(FixedColors.ToRgb(b, color.C0, color.C1, color.C2, color.C3));
        }

        string key = "t|" + Matrix(patternTransform, 4) + "|" + tint;
        if (_s.ObjectDefs.TryGetValue((p, key), out string? existing))
        {
            return existing;
        }

        var child = new FixedComposer(_s, _b, PdfMatrix.Translation(-bb.Left, -bb.Bottom), tint);
        cell.Replay(child);
        string content = child.Captured();
        string id = _s.NewId('t');
        _s.ObjectDefs[(p, key)] = id;
        var sb = _s.Defs;
        sb.Append("<pattern id=\"").Append(id).Append("\" patternUnits=\"userSpaceOnUse\" width=\"");
        FixedColors.AppendNum(sb, xs, 4);
        sb.Append("\" height=\"");
        FixedColors.AppendNum(sb, ys, 4);
        sb.Append("\" patternTransform=\"").Append(Matrix(patternTransform)).Append("\">");
        if (bb.Width < xs - 1e-6 || bb.Height < ys - 1e-6)
        {
            string clip = _s.NewId('c');
            sb.Append("<clipPath id=\"").Append(clip).Append("\"><rect width=\"");
            FixedColors.AppendNum(sb, bb.Width, 4);
            sb.Append("\" height=\"");
            FixedColors.AppendNum(sb, bb.Height, 4);
            sb.Append("\"/></clipPath><g clip-path=\"url(#").Append(clip).Append(")\">").Append(content).Append("</g>");
        }
        else
        {
            sb.Append(content);
        }

        sb.Append("</pattern>");
        return id;
    }

    /// <summary>
    /// A linear or radial gradient for an axial or radial shading. <paramref name="toPx"/> maps the shading's space to output pixels. Returns
    /// null with a reason for shadings SVG can't draw (function-based, mesh, or radial cones the browser would draw differently).
    /// </summary>
    private string? GradientDef(PdfShading sh, in PdfMatrix toPx, in PdfMatrix elementT, out string? clipD, out string? fail)
    {
        clipD = null;
        fail = null;
        if (sh.ShadingType is not (2 or 3))
        {
            fail = sh.ShadingType == 1 ? "function-based shading" : "mesh shading";
            return null;
        }

        if (!sh.HasFunction || sh.Coords.Count < (sh.ShadingType == 2 ? 4 : 6) || !Invert(elementT, out PdfMatrix inv))
        {
            fail = "shading without a usable function or coordinates";
            return null;
        }

        IReadOnlyList<double> c = sh.Coords;
        PdfMatrix gradT = toPx.Then(inv);
        string key = "g|" + Matrix(gradT, 4) + "|" + sh.ExtendStart + sh.ExtendEnd;
        if (_s.ObjectDefs.TryGetValue((sh, key), out string? existing))
        {
            clipD = ShadingClip(sh, toPx);
            return existing;
        }

        string? stops = Stops(sh);
        if (stops is null)
        {
            fail = "shading function could not be sampled";
            return null;
        }

        string id = _s.NewId('g');
        var sb = _s.Defs;
        if (sh.ShadingType == 2)
        {
            if (c[0] == c[2] && c[1] == c[3])
            {
                fail = "degenerate axial shading";
                return null;
            }

            sb.Append("<linearGradient id=\"").Append(id).Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"");
            FixedColors.AppendNum(sb, c[0], 4);
            sb.Append("\" y1=\"");
            FixedColors.AppendNum(sb, c[1], 4);
            sb.Append("\" x2=\"");
            FixedColors.AppendNum(sb, c[2], 4);
            sb.Append("\" y2=\"");
            FixedColors.AppendNum(sb, c[3], 4);
            sb.Append("\" gradientTransform=\"").Append(Matrix(gradT)).Append("\">").Append(stops).Append("</linearGradient>");
        }
        else
        {
            double x0 = c[0], y0 = c[1], r0 = c[2], x1 = c[3], y1 = c[4], r1 = c[5];
            double dist = Math.Sqrt(((x1 - x0) * (x1 - x0)) + ((y1 - y0) * (y1 - y0)));
            if (!(r1 > 0) || r0 < 0 || dist + r0 > r1 + 1e-9)
            {
                fail = "radial shading whose circles are not nested";
                return null;
            }

            if (r0 > 0 && !sh.ExtendStart)
            {
                fail = "radial shading with an unextended inner circle";
                return null;
            }

            sb.Append("<radialGradient id=\"").Append(id).Append("\" gradientUnits=\"userSpaceOnUse\" cx=\"");
            FixedColors.AppendNum(sb, x1, 4);
            sb.Append("\" cy=\"");
            FixedColors.AppendNum(sb, y1, 4);
            sb.Append("\" r=\"");
            FixedColors.AppendNum(sb, r1, 4);
            sb.Append("\" fx=\"");
            FixedColors.AppendNum(sb, x0, 4);
            sb.Append("\" fy=\"");
            FixedColors.AppendNum(sb, y0, 4);
            sb.Append("\" fr=\"");
            FixedColors.AppendNum(sb, r0, 4);
            sb.Append("\" gradientTransform=\"").Append(Matrix(gradT)).Append("\">").Append(stops).Append("</radialGradient>");
        }

        _s.ObjectDefs[(sh, key)] = id;
        clipD = ShadingClip(sh, toPx);
        return id;
    }

    /// <summary>The area an unextended gradient is limited to, in output pixels, or null when it extends both ways.</summary>
    private static string? ShadingClip(PdfShading sh, in PdfMatrix toPx)
    {
        IReadOnlyList<double> c = sh.Coords;
        if (sh.ShadingType == 2 && c.Count >= 4 && (!sh.ExtendStart || !sh.ExtendEnd))
        {
            const double Big = 1e5;
            double dx = c[2] - c[0], dy = c[3] - c[1];
            double len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len <= 0)
            {
                return null;
            }

            double ux = dx / len, uy = dy / len, nx = -uy, ny = ux;
            double sx = sh.ExtendStart ? c[0] - (ux * Big) : c[0], sy = sh.ExtendStart ? c[1] - (uy * Big) : c[1];
            double ex = sh.ExtendEnd ? c[2] + (ux * Big) : c[2], ey = sh.ExtendEnd ? c[3] + (uy * Big) : c[3];
            var sb = new StringBuilder();
            Point(sb.Append('M'), toPx, sx + (nx * Big), sy + (ny * Big), 2);
            Point(sb.Append('L'), toPx, ex + (nx * Big), ey + (ny * Big), 2);
            Point(sb.Append('L'), toPx, ex - (nx * Big), ey - (ny * Big), 2);
            Point(sb.Append('L'), toPx, sx - (nx * Big), sy - (ny * Big), 2);
            return sb.Append('Z').ToString();
        }

        if (sh.ShadingType == 3 && c.Count >= 6 && !sh.ExtendEnd)
        {
            // The end circle as four arcs (cubics) so the clip needs no arc support.
            double cx = c[3], cy = c[4], r = c[5], k = 0.5522847498 * r;
            var sb = new StringBuilder();
            Point(sb.Append('M'), toPx, cx + r, cy, 2);
            Point(sb.Append('C'), toPx, cx + r, cy + k, 2);
            Point(sb.Append(' '), toPx, cx + k, cy + r, 2);
            Point(sb.Append(' '), toPx, cx, cy + r, 2);
            Point(sb.Append('C'), toPx, cx - k, cy + r, 2);
            Point(sb.Append(' '), toPx, cx - r, cy + k, 2);
            Point(sb.Append(' '), toPx, cx - r, cy, 2);
            Point(sb.Append('C'), toPx, cx - r, cy - k, 2);
            Point(sb.Append(' '), toPx, cx - k, cy - r, 2);
            Point(sb.Append(' '), toPx, cx, cy - r, 2);
            Point(sb.Append('C'), toPx, cx + k, cy - r, 2);
            Point(sb.Append(' '), toPx, cx + r, cy - k, 2);
            Point(sb.Append(' '), toPx, cx + r, cy, 2);
            return sb.Append('Z').ToString();
        }

        return null;
    }

    /// <summary>Gradient stops from the shading's function: sampled, then reduced to the points where the colour stops being a straight line.</summary>
    private static string? Stops(PdfShading sh)
    {
        double t0 = sh.Domain.Count >= 2 ? sh.Domain[0] : 0;
        double t1 = sh.Domain.Count >= 2 ? sh.Domain[1] : 1;
        if (!double.IsFinite(t0) || !double.IsFinite(t1))
        {
            return null;
        }

        int n = MaxGradientSamples;
        var colors = new (byte R, byte G, byte B)[n + 1];
        Span<double> parameters = stackalloc double[1];
        Span<double> comps = stackalloc double[8];
        PdfColorSpace fs = sh.FinalSpace;
        if (sh.ParameterCount != 1 || sh.ColorComponentCount > 8)
        {
            return null;
        }

        for (int i = 0; i <= n; i++)
        {
            parameters[0] = t0 + ((t1 - t0) * i / n);
            comps.Clear();
            sh.Evaluate(parameters, comps);
            colors[i] = FixedColors.ToRgb(fs, comps[0], comps[1], comps[2], comps[3]);
        }

        var keep = new bool[n + 1];
        keep[0] = true;
        keep[n] = true;
        var work = new Stack<(int, int)>();
        work.Push((0, n));
        while (work.Count > 0)
        {
            (int lo, int hi) = work.Pop();
            double worst = 0;
            int at = -1;
            for (int i = lo + 1; i < hi; i++)
            {
                double f = (double)(i - lo) / (hi - lo);
                double d = Math.Max(Math.Abs(colors[i].R - (colors[lo].R + ((colors[hi].R - colors[lo].R) * f))),
                    Math.Max(Math.Abs(colors[i].G - (colors[lo].G + ((colors[hi].G - colors[lo].G) * f))),
                        Math.Abs(colors[i].B - (colors[lo].B + ((colors[hi].B - colors[lo].B) * f)))));
                if (d > worst)
                {
                    worst = d;
                    at = i;
                }
            }

            if (at >= 0 && worst > 1.5)
            {
                keep[at] = true;
                work.Push((lo, at));
                work.Push((at, hi));
            }
        }

        var sb = new StringBuilder();
        for (int i = 0; i <= n; i++)
        {
            if (!keep[i])
            {
                continue;
            }

            sb.Append("<stop offset=\"");
            FixedColors.AppendNum(sb, (double)i / n, 4);
            sb.Append("\" stop-color=\"").Append(FixedColors.HexColor(colors[i])).Append("\"/>");
        }

        return sb.ToString();
    }

    // ---- sh operator ----------------------------------------------------------------------------------------------------------------

    public override void PaintShading(PdfShading shading, in PdfGraphicsState state)
    {
        if (!CountElement())
        {
            return;
        }

        ApplyOpState(state);
        PdfMatrix toPx = state.Ctm.Then(_out);
        var page = new PdfBounds(0, 0, _s.WidthPx, _s.HeightPx);
        if (!toPx.IsFinite)
        {
            return;
        }

        string? id = GradientDef(shading, toPx, PdfMatrix.Identity, out string? clipD, out string? fail);
        if (id is null)
        {
            RasterFallback(page, fail ?? "shading");
            return;
        }

        string? boxD = null;
        if (shading.BBox is { } bb)
        {
            var sb = new StringBuilder();
            Point(sb.Append('M'), toPx, bb.Left, bb.Bottom, 2);
            Point(sb.Append('L'), toPx, bb.Right, bb.Bottom, 2);
            Point(sb.Append('L'), toPx, bb.Right, bb.Top, 2);
            Point(sb.Append('L'), toPx, bb.Left, bb.Top, 2);
            boxD = sb.Append('Z').ToString();
        }

        int pushed = 0;
        if (clipD is not null)
        {
            Push(new Frame { ClipId = ClipDef(clipD, false) });
            pushed++;
        }

        if (boxD is not null)
        {
            Push(new Frame { ClipId = ClipDef(boxD, false) });
            pushed++;
        }

        var decl = new StringBuilder("fill:url(#").Append(id).Append(')');
        if (state.FillAlpha < 0.9995)
        {
            decl.Append(";fill-opacity:");
            FixedColors.AppendNum(decl, state.FillAlpha, 3);
        }

        EnsureSeg();
        _cv.Seg.Append("<rect class=\"").Append(_s.StyleClass(decl.ToString())).Append("\" width=\"");
        FixedColors.AppendNum(_cv.Seg, _s.WidthPx);
        _cv.Seg.Append("\" height=\"");
        FixedColors.AppendNum(_cv.Seg, _s.HeightPx);
        _cv.Seg.Append("\"/>");
        for (int i = 0; i < pushed; i++)
        {
            Pop();
        }
    }

    // ---- raster fallback ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Draws the area of an element from the page picture, where the element can't be written as markup. The picture is the whole page drawn by
    /// the bridge, so the piece also holds what lies under the element; painted at the element's place in the order it covers the same pixels
    /// with the same colours. The reason is counted and reported once per page.
    /// </summary>
    private void RasterFallback(PdfBounds px, string reason)
    {
        _s.CountFallback(reason);
        if (_isCell)
        {
            // A pattern cell has its own space; the page picture can't stand in for it.
            return;
        }

        double x0 = Math.Max(0, Math.Floor(px.Left - 1));
        double y0 = Math.Max(0, Math.Floor(px.Bottom - 1));
        double x1 = Math.Min(_s.WidthPx, Math.Ceiling(px.Right + 1));
        double y1 = Math.Min(_s.HeightPx, Math.Ceiling(px.Top + 1));
        if (!(x1 > x0) || !(y1 > y0))
        {
            return;
        }

        if (!_s.TakeRasterPiece())
        {
            return;
        }

        OneImage.Image? raster = _s.GetRaster(out double dpi);
        if (raster is null)
        {
            return;
        }

        // Output pixels per raster pixel.
        double k = _s.PxPerPt * 72.0 / dpi;
        int rx = Math.Clamp((int)Math.Floor(x0 / k), 0, raster.Width - 1);
        int ry = Math.Clamp((int)Math.Floor(y0 / k), 0, raster.Height - 1);
        int rr = Math.Clamp((int)Math.Ceiling(x1 / k), rx + 1, raster.Width);
        int rb = Math.Clamp((int)Math.Ceiling(y1 / k), ry + 1, raster.Height);
        string? url = _s.RasterPiece(raster, rx, ry, rr - rx, rb - ry);
        if (url is null)
        {
            return;
        }

        EnsureSeg();
        StringBuilder sb = _cv.Seg;
        sb.Append("<image href=\"").Append(url).Append("\" x=\"");
        FixedColors.AppendNum(sb, rx * k);
        sb.Append("\" y=\"");
        FixedColors.AppendNum(sb, ry * k);
        sb.Append("\" width=\"");
        FixedColors.AppendNum(sb, (rr - rx) * k);
        sb.Append("\" height=\"");
        FixedColors.AppendNum(sb, (rb - ry) * k);
        sb.Append("\" preserveAspectRatio=\"none\"/>");
    }
}
