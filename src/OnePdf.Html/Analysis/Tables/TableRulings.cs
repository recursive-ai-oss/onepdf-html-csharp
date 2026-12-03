namespace OnePdf.Html;

/// <summary>A straight rule on the page in upright page space: horizontal (<c>Y</c> constant) or vertical (<c>X</c> constant).</summary>
internal readonly record struct Rule(double Pos, double From, double To, double Width);

/// <summary>A filled area (a cell or row background) and how dark it is, 0 black to 1 white.</summary>
internal readonly record struct Fill(double Left, double Bottom, double Right, double Top, double Shade);

/// <summary>
/// Collects what a table is drawn with: horizontal and vertical rules (stroked lines, the edges of stroked rectangles, thin filled rectangles) and filled
/// areas, in upright page space. Curves, slanted lines, white paint and anything beyond the caps are ignored: the caps keep a page of vector art from
/// costing more than the page's text does.
/// </summary>
internal sealed class TableRulings : PdfDevice
{
    internal const int MaxRules = 20_000;
    internal const int MaxFills = 20_000;
    internal const int MaxArt = 20_000;
    private const double Axis = 0.6;
    private const double ThinFill = 1.8;

    private readonly double _height;

    internal TableRulings(double pageHeight)
    {
        _height = pageHeight;
    }

    internal List<Rule> Horizontal { get; } = [];

    internal List<Rule> Vertical { get; } = [];

    internal List<Fill> Fills { get; } = [];

    /// <summary>Boxes of drawn shapes that are not rules or rectangles (curves, slanted lines): the marks of a map, a chart or a diagram, which a table does not have.</summary>
    internal List<PdfRectangle> Art { get; } = [];

    /// <summary>Where images were drawn.</summary>
    internal List<PdfRectangle> Images { get; } = [];

    internal bool Truncated { get; private set; }

    /// <summary>The same rules, fills, art and pictures as a <see cref="TableFrame"/> sees them: a horizontal rule of the page is a vertical one in a frame turned a quarter.</summary>
    internal TableRulings Turned(TableFrame frame)
    {
        var t = new TableRulings(frame.Height) { Truncated = Truncated };
        foreach (Rule r in Horizontal)
        {
            t.AddTurned(frame.Map(r.From, r.Pos), frame.Map(r.To, r.Pos), r.Width);
        }

        foreach (Rule r in Vertical)
        {
            t.AddTurned(frame.Map(r.Pos, r.From), frame.Map(r.Pos, r.To), r.Width);
        }

        foreach (Fill f in Fills)
        {
            PdfRectangle b = frame.Map(new PdfRectangle(f.Left, f.Bottom, f.Right, f.Top));
            t.Fills.Add(new Fill(b.Left, b.Bottom, b.Right, b.Top, f.Shade));
        }

        foreach (PdfRectangle a in Art)
        {
            t.Art.Add(frame.Map(a));
        }

        foreach (PdfRectangle i in Images)
        {
            t.Images.Add(frame.Map(i));
        }

        return t;
    }

    private void AddTurned((double X, double Y) a, (double X, double Y) b, double width)
    {
        if (Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y))
        {
            Horizontal.Add(new Rule((a.Y + b.Y) / 2, Math.Min(a.X, b.X), Math.Max(a.X, b.X), width));
        }
        else
        {
            Vertical.Add(new Rule((a.X + b.X) / 2, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y), width));
        }
    }

    public override void DrawImage(in PdfImage image, in PdfGraphicsState state)
    {
        PdfMatrix m = state.Ctm;
        double x0 = double.MaxValue;
        double y0 = double.MaxValue;
        double x1 = double.MinValue;
        double y1 = double.MinValue;
        for (int i = 0; i < 4; i++)
        {
            (double x, double y) = m.Transform(i & 1, i >> 1);
            x0 = Math.Min(x0, x);
            x1 = Math.Max(x1, x);
            y0 = Math.Min(y0, y);
            y1 = Math.Max(y1, y);
        }

        if (double.IsFinite(x0 + x1 + y0 + y1) && Images.Count < MaxArt)
        {
            Images.Add(new PdfRectangle(x0, _height - y1, x1, _height - y0));
        }
    }

    public override void FillPath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => Add(path, state, true, false);

    public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => Add(path, state, false, true);

    public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => Add(path, state, true, true);

    private void Add(in PdfPath path, in PdfGraphicsState state, bool fill, bool stroke)
    {
        if (path.IsEmpty || Horizontal.Count + Vertical.Count >= MaxRules)
        {
            Truncated |= Horizontal.Count + Vertical.Count >= MaxRules;
            return;
        }

        PdfMatrix m = state.Ctm;
        if (!m.IsFinite)
        {
            return;
        }

        double fillShade = fill && state.FillAlpha > 0.2 ? Shade(state.FillColor) : 2;
        double strokeShade = stroke && state.StrokeAlpha > 0.2 ? Shade(state.StrokeColor) : 2;
        double lineWidth = Math.Max(state.LineWidth * Math.Sqrt(Math.Abs(m.Determinant)), 0.25);
        bool strokes = stroke && strokeShade <= 0.97;
        bool fills = fill && fillShade <= 0.97;
        if (!strokes && !fills)
        {
            return;
        }

        ReadOnlySpan<byte> verbs = path.VerbBytes.Span;
        ReadOnlySpan<double> pts = path.Points.Span;
        int p = 0;
        double sx = 0, sy = 0, cx = 0, cy = 0;
        var poly = new List<(double X, double Y)>(8);
        bool curved = false;

        void Flush(bool closed)
        {
            if (poly.Count >= 2 && !curved)
            {
                Subpath(poly, closed, fills, fillShade, strokes, lineWidth);
            }
            else if (poly.Count >= 1 && curved)
            {
                AddArt(poly);
            }

            poly.Clear();
            curved = false;
        }

        for (int i = 0; i < verbs.Length; i++)
        {
            switch ((PdfPathVerb)verbs[i])
            {
                case PdfPathVerb.Move:
                    Flush(false);
                    if (p + 2 > pts.Length)
                    {
                        return;
                    }

                    sx = cx = pts[p++];
                    sy = cy = pts[p++];
                    poly.Add(Map(m, cx, cy));
                    break;
                case PdfPathVerb.Line:
                    if (p + 2 > pts.Length)
                    {
                        return;
                    }

                    cx = pts[p++];
                    cy = pts[p++];
                    poly.Add(Map(m, cx, cy));
                    break;
                case PdfPathVerb.Curve:
                    if (p + 6 > pts.Length)
                    {
                        return;
                    }

                    cx = pts[p + 4];
                    cy = pts[p + 5];
                    p += 6;
                    poly.Add(Map(m, cx, cy));
                    curved = true;
                    break;
                case PdfPathVerb.Close:
                    Flush(true);
                    cx = sx;
                    cy = sy;
                    break;
            }
        }

        Flush(false);
    }

    private void AddArt(List<(double X, double Y)> pts)
    {
        if (Art.Count >= MaxArt)
        {
            return;
        }

        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach ((double x, double y) in pts)
        {
            l = Math.Min(l, x);
            r = Math.Max(r, x);
            b = Math.Min(b, y);
            t = Math.Max(t, y);
        }

        // Control points were not kept for curves, so a curve's box is that of its end points: good enough to say where marks are.
        if (double.IsFinite(l + r + b + t))
        {
            Art.Add(new PdfRectangle(l, b, r, t));
        }
    }

    private (double X, double Y) Map(in PdfMatrix m, double x, double y)
    {
        (double ox, double oy) = m.Transform(x, y);
        // The display list's output space has y down; the converter's page space has y up.
        return (ox, _height - oy);
    }

    private void Subpath(List<(double X, double Y)> poly, bool closed, bool fills, double fillShade, bool strokes, double width)
    {
        int n = poly.Count;
        // A rectangle: four corners (a fifth that returns to the first is allowed), axis aligned.
        if (n == 5 && Near(poly[0], poly[4]))
        {
            n = 4;
        }

        if (n == 4 && IsRect(poly))
        {
            double l = Math.Min(Math.Min(poly[0].X, poly[1].X), Math.Min(poly[2].X, poly[3].X));
            double r = Math.Max(Math.Max(poly[0].X, poly[1].X), Math.Max(poly[2].X, poly[3].X));
            double b = Math.Min(Math.Min(poly[0].Y, poly[1].Y), Math.Min(poly[2].Y, poly[3].Y));
            double t = Math.Max(Math.Max(poly[0].Y, poly[1].Y), Math.Max(poly[2].Y, poly[3].Y));
            if (fills)
            {
                double w = r - l;
                double h = t - b;
                if (h <= ThinFill && w >= 3)
                {
                    Horizontal.Add(new Rule((b + t) / 2, l, r, Math.Max(h, 0.25)));
                }
                else if (w <= ThinFill && h >= 3)
                {
                    Vertical.Add(new Rule((l + r) / 2, b, t, Math.Max(w, 0.25)));
                }
                else if (w >= 4 && h >= 4 && Fills.Count < MaxFills)
                {
                    Fills.Add(new Fill(l, b, r, t, fillShade));
                }
            }

            if (strokes)
            {
                Horizontal.Add(new Rule(b, l, r, width));
                Horizontal.Add(new Rule(t, l, r, width));
                Vertical.Add(new Rule(l, b, t, width));
                Vertical.Add(new Rule(r, b, t, width));
            }

            return;
        }

        if (!strokes)
        {
            return;
        }

        int last = closed ? n : n - 1;
        for (int i = 0; i < last; i++)
        {
            (double x0, double y0) = poly[i];
            (double x1, double y1) = poly[(i + 1) % n];
            if (Math.Abs(y1 - y0) > Axis && Math.Abs(x1 - x0) > Axis && Math.Abs(x1 - x0) + Math.Abs(y1 - y0) >= 4)
            {
                AddArt([(x0, y0), (x1, y1)]);
            }

            if (Math.Abs(y1 - y0) <= Axis && Math.Abs(x1 - x0) >= 3)
            {
                Horizontal.Add(new Rule((y0 + y1) / 2, Math.Min(x0, x1), Math.Max(x0, x1), width));
            }
            else if (Math.Abs(x1 - x0) <= Axis && Math.Abs(y1 - y0) >= 3)
            {
                Vertical.Add(new Rule((x0 + x1) / 2, Math.Min(y0, y1), Math.Max(y0, y1), width));
            }
        }
    }

    private static bool Near((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) <= Axis && Math.Abs(a.Y - b.Y) <= Axis;

    private static bool IsRect(List<(double X, double Y)> p)
    {
        // Edges alternate between horizontal and vertical; the direction of an edge is its longer component, so a thin rectangle's short edge is not mistaken for both.
        bool? previous = null;
        for (int i = 0; i < 4; i++)
        {
            (double x0, double y0) = p[i];
            (double x1, double y1) = p[(i + 1) % 4];
            double dx = Math.Abs(x1 - x0);
            double dy = Math.Abs(y1 - y0);
            bool horizontal = dx >= dy;
            if (Math.Min(dx, dy) > Axis || (previous is not null && previous == horizontal))
            {
                return false;
            }

            previous = horizontal;
        }

        return true;
    }

    /// <summary>How light a colour is: 0 black to 1 white; 2 for a colour that cannot be judged (patterns).</summary>
    private static double Shade(in PdfColor c)
    {
        if (c.Pattern is not null)
        {
            return 2;
        }

        switch (c.Space.Kind)
        {
            case PdfColorSpaceKind.DeviceGray:
            case PdfColorSpaceKind.CalGray:
                return Math.Clamp(c.C0, 0, 1);
            case PdfColorSpaceKind.DeviceRgb:
            case PdfColorSpaceKind.CalRgb:
                return Math.Clamp((0.299 * c.C0) + (0.587 * c.C1) + (0.114 * c.C2), 0, 1);
            case PdfColorSpaceKind.DeviceCmyk:
                return Math.Clamp((1 - Math.Min(1, c.C0 + c.C3)) * 0.3 + (1 - Math.Min(1, c.C1 + c.C3)) * 0.59 + (1 - Math.Min(1, c.C2 + c.C3)) * 0.11, 0, 1);
            default:
                return c.ComponentCount switch
                {
                    1 => Math.Clamp(c.C0, 0, 1),
                    3 => Math.Clamp((0.299 * c.C0) + (0.587 * c.C1) + (0.114 * c.C2), 0, 1),
                    _ => 0.5,
                };
        }
    }
}
