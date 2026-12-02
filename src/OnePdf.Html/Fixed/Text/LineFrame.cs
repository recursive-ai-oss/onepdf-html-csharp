namespace OnePdf.Html;

/// <summary>
/// The frame of one positioned line: a CSS box whose text runs along the x axis of the first glyph's matrix. Glyph j of the line is placed by its
/// distance along that axis (<c>u</c>) and its offset from the baseline (<c>v</c>), both in the frame's local CSS pixels, where the
/// first glyph's em is <see cref="Scale"/> px, so a transform maps the frame to the page. Glyphs whose matrices differ from the first glyph's only
/// by a uniform factor (a different font size in the same text matrix) share the frame; others start a new one.
/// </summary>
internal readonly struct LineFrame
{
    private const double Tolerance = 2e-3;

    private readonly double _a, _b, _c, _d, _det;

    private LineFrame(PdfMatrix m, double scale, double pxPerPt)
    {
        _a = m.A;
        _b = m.B;
        _c = m.C;
        _d = m.D;
        _det = (_a * _d) - (_b * _c);
        OriginX = m.E;
        OriginY = m.F;
        Scale = scale;
        PxPerPt = pxPerPt;
    }

    internal double OriginX { get; }

    internal double OriginY { get; }

    /// <summary>Local CSS pixels per em of the first glyph.</summary>
    internal double Scale { get; }

    internal double PxPerPt { get; }

    /// <summary>The em size of the first glyph in points.</summary>
    internal double EmPoints => Scale == 0 ? 0 : Math.Sqrt((_c * _c) + (_d * _d));

    /// <summary>Starts a frame at a glyph. Null when the matrix cannot carry text (no area, not finite).</summary>
    internal static LineFrame? Create(PdfMatrix m, double pxPerPt)
    {
        double em = Math.Sqrt((m.C * m.C) + (m.D * m.D));
        double det = (m.A * m.D) - (m.B * m.C);
        if (!m.IsFinite || !(em > 1e-6) || !(Math.Abs(det) > 1e-9 * em * em))
        {
            return null;
        }

        // The frame's em is the glyph's size in page pixels, so upright text needs no scaling at all and is laid out like ordinary text. Chrome keeps
        // tiny font sizes from shrinking below its minimum, so a frame of very small text is drawn at a larger local size and scaled down.
        double px = em * pxPerPt;
        double scale = px >= 10 ? px : 10;
        return new LineFrame(m, scale, pxPerPt);
    }

    /// <summary>
    /// Whether a glyph with matrix <paramref name="m"/> can sit in this frame, and if so where: <paramref name="u"/> along the baseline, <paramref name="v"/>
    /// below it and <paramref name="size"/>, its font size, all in local CSS pixels.
    /// </summary>
    internal bool TryPlace(PdfMatrix m, out double u, out double v, out double size)
    {
        u = v = size = 0;
        double q11 = ((_d * m.A) - (_c * m.B)) / _det;
        double q12 = ((_d * m.C) - (_c * m.D)) / _det;
        double q21 = ((-_b * m.A) + (_a * m.B)) / _det;
        double q22 = ((-_b * m.C) + (_a * m.D)) / _det;
        double lambda = q22;
        if (!(lambda > 1e-6) || Math.Abs(q11 - lambda) > Tolerance * lambda || Math.Abs(q12) > Tolerance * lambda || Math.Abs(q21) > Tolerance * lambda)
        {
            return false;
        }

        double dx = m.E - OriginX;
        double dy = m.F - OriginY;
        double gx = ((_d * dx) - (_c * dy)) / _det;
        double gy = ((-_b * dx) + (_a * dy)) / _det;
        u = gx * Scale;
        v = -gy * Scale;
        size = lambda * Scale;
        return double.IsFinite(u) && double.IsFinite(v);
    }

    /// <summary>The CSS <c>transform</c> that maps the frame to the page's CSS pixels, with the frame's origin <paramref name="shift"/> local pixels along the baseline.</summary>
    internal string Transform(double shift)
    {
        double pxPerPt = PxPerPt;
        double k = pxPerPt / Scale;
        double ox = OriginX + (_a * shift / Scale);
        double oy = OriginY + (_b * shift / Scale);
        return "matrix(" + Fmt(_a * k) + "," + Fmt(_b * k) + "," + Fmt(-_c * k) + "," + Fmt(-_d * k) + "," + Fmt(ox * pxPerPt) + "," + Fmt(oy * pxPerPt) + ")";
    }

    private static string Fmt(double v)
    {
        if (!double.IsFinite(v))
        {
            return "0";
        }

        double r = Math.Round(v, 6, MidpointRounding.AwayFromZero);
        return r == 0 ? "0" : r.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
    }
}
