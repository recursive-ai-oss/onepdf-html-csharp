using System.Security.Cryptography;
using OneFont;

namespace OnePdf.Html;

/// <summary>One distinct glyph shape of a font on a page: its outline in font units (1000 per em, y up) and its advance.</summary>
internal sealed class GlyphShape
{
    internal GlyphShape(int font, int id, GlyphOutline? outline, int advance, bool blank)
    {
        Font = font;
        Id = id;
        Outline = outline;
        Advance = advance;
        Blank = blank;
    }

    /// <summary>The page font this shape belongs to.</summary>
    internal int Font { get; }

    /// <summary>Position among the font's shapes, in order of first use.</summary>
    internal int Id { get; }

    internal GlyphOutline? Outline { get; }

    /// <summary>The advance in font units (1000 per em).</summary>
    internal int Advance { get; }

    /// <summary>True for a glyph that draws nothing (a space).</summary>
    internal bool Blank { get; }

    /// <summary>The private-use character the shape is reached by in the font written for it.</summary>
    internal int Character => Id < 6400 ? 0xE000 + Id : 0xF0000 + (Id - 6400);
}

/// <summary>A PDF font as one page uses it: the shapes it showed and what the page's text says about its characters.</summary>
internal sealed class PageFont
{
    // The most shapes one font may have on a page: the private-use ranges below hold 6400 + 65534 characters and a font holds 65535 glyphs.
    internal const int MaxShapes = 60_000;

    private readonly Dictionary<(int Code, int GlyphId), GlyphShape?> _byCode = [];
    private readonly Dictionary<(long, long, int), GlyphShape> _byHash = [];

    internal PageFont(int index) => Index = index;

    internal int Index { get; }

    /// <summary>The font's name in the PDF (with its subset tag, if any).</summary>
    internal string Name { get; init; } = string.Empty;

    /// <summary>The font dictionary's <c>/BaseFont</c>, which is the name the text extraction reports for the font's glyphs; null for a font with no dictionary.</summary>
    internal string? BaseFont { get; init; }

    internal List<GlyphShape> Shapes { get; } = [];

    /// <summary>Characters of the text in this font, with the advances glyphs showing them had, most frequent first used for the text font.</summary>
    internal Dictionary<int, Dictionary<int, int>> CharAdvances { get; } = [];

    /// <summary>The shape of a glyph as the font program draws it, or null when it cannot be written as a web font glyph.</summary>
    internal GlyphShape? GetShape(in PdfGlyph glyph)
    {
        var key = (glyph.Code, glyph.GlyphId);
        if (_byCode.TryGetValue(key, out GlyphShape? known))
        {
            return known;
        }

        GlyphShape? shape = Build(glyph);
        _byCode[key] = shape;
        return shape;
    }

    private GlyphShape? Build(in PdfGlyph glyph)
    {
        double w = glyph.Width * 1000.0;
        if (!double.IsFinite(w) || w < 0 || w > 65535)
        {
            return null;
        }

        int advance = (int)Math.Round(w, MidpointRounding.AwayFromZero);
        PdfPath path = glyph.Outline;
        if (path.IsEmpty)
        {
            return Intern(null, advance, true, 0, 0);
        }

        ReadOnlySpan<byte> verbs = path.VerbBytes.Span;
        ReadOnlySpan<double> pts = path.Points.Span;
        if (verbs.Length > 1 << 17)
        {
            return null;
        }

        var builder = new GlyphOutlineBuilder();
        var bytes = new List<byte>(verbs.Length * 6);
        int p = 0;
        bool any = false;
        foreach (byte v in verbs)
        {
            switch ((PdfPathVerb)v)
            {
                case PdfPathVerb.Move:
                    if (!Point(pts, ref p, out float x0, out float y0))
                    {
                        return null;
                    }

                    builder.MoveTo(x0, y0);
                    Mix(bytes, 1, x0, y0);
                    any = true;
                    break;
                case PdfPathVerb.Line:
                    if (!Point(pts, ref p, out float x1, out float y1))
                    {
                        return null;
                    }

                    builder.LineTo(x1, y1);
                    Mix(bytes, 2, x1, y1);
                    any = true;
                    break;
                case PdfPathVerb.Curve:
                    if (!Point(pts, ref p, out float c1x, out float c1y) || !Point(pts, ref p, out float c2x, out float c2y) || !Point(pts, ref p, out float ex, out float ey))
                    {
                        return null;
                    }

                    builder.CubicTo(c1x, c1y, c2x, c2y, ex, ey);
                    Mix(bytes, 3, c1x, c1y);
                    Mix(bytes, 0, c2x, c2y);
                    Mix(bytes, 0, ex, ey);
                    any = true;
                    break;
                case PdfPathVerb.Close:
                    builder.Close();
                    bytes.Add(4);
                    break;
                default:
                    return null;
            }
        }

        if (!any)
        {
            return Intern(null, advance, true, 0, 0);
        }

        byte[] hash = SHA256.HashData(bytes.ToArray());
        long h1 = BitConverter.ToInt64(hash, 0);
        long h2 = BitConverter.ToInt64(hash, 8);
        return Intern(builder.ToOutline(), advance, false, h1, h2);
    }

    private GlyphShape? Intern(GlyphOutline? outline, int advance, bool blank, long h1, long h2)
    {
        var key = (h1, h2, advance);
        if (_byHash.TryGetValue(key, out GlyphShape? existing))
        {
            return existing;
        }

        if (Shapes.Count >= MaxShapes)
        {
            return null;
        }

        var shape = new GlyphShape(Index, Shapes.Count, outline, advance, blank);
        Shapes.Add(shape);
        _byHash[key] = shape;
        return shape;
    }

    // Font units are 1/1000 em; whole units are plenty for outlines and keep the charstrings short.
    private static bool Point(ReadOnlySpan<double> pts, ref int p, out float x, out float y)
    {
        x = y = 0;
        if (p + 2 > pts.Length)
        {
            return false;
        }

        double dx = Math.Round(pts[p] * 1000.0);
        double dy = Math.Round(pts[p + 1] * 1000.0);
        p += 2;
        if (!(Math.Abs(dx) <= 16000 && Math.Abs(dy) <= 16000))
        {
            return false;
        }

        x = (float)dx;
        y = (float)dy;
        return true;
    }

    private static void Mix(List<byte> bytes, byte tag, float x, float y)
    {
        if (tag != 0)
        {
            bytes.Add(tag);
        }

        int ix = (int)x;
        int iy = (int)y;
        bytes.Add((byte)ix);
        bytes.Add((byte)(ix >> 8));
        bytes.Add((byte)iy);
        bytes.Add((byte)(iy >> 8));
    }
}

/// <summary>One glyph of the page content as the pre-pass saw it.</summary>
internal sealed class CapturedGlyph
{
    internal int Run;
    internal int Font;
    internal int Code;
    internal string? Unicode;
    internal double Width;
    internal PdfMatrix Matrix;
    internal GlyphShape? Shape;
}

/// <summary>One shown string of the page content as the pre-pass saw it, and what the composer told the renderer about it.</summary>
internal sealed class CapturedRun
{
    internal int Index;
    internal int FirstGlyph;
    internal int GlyphCount;
    internal int Barrier;
    internal bool Annotation;
    internal bool IsVertical;

    /// <summary>The run is drawn as text (render mode fill, not Type 3, solid colour) and every glyph has a shape.</summary>
    internal bool Decor;
    internal string Compositing = string.Empty;

    /// <summary>Set when the composer called <see cref="FixedTextRenderer.Render"/> for the run.</summary>
    internal bool Called;
    internal string? FillCss;
    internal bool Visible;

    /// <summary>The shell node (in a frame) the run's visible text goes into, or -1 when it goes into the renderer's own container.</summary>
    internal int Shell = -1;

    /// <summary>The z-index the composer gave the run.</summary>
    internal int Z;
    internal RunKey Key;
}

/// <summary>What identifies a shown string between the pre-pass and the composer's call: the text matrix, the position, the font and the bytes.</summary>
internal readonly record struct RunKey(double A, double B, double C, double D, double E, double F, double CtmE, double CtmF, string Font, double Size, int Codes)
{
    internal static RunKey From(in PdfGlyphRun run, in PdfGraphicsState state)
    {
        PdfMatrix t = run.TextMatrix;
        int h = 17;
        foreach (byte b in run.Codes.Span)
        {
            h = unchecked((h * 31) + b);
        }

        return new RunKey(t.A, t.B, t.C, t.D, t.E, t.F, state.Ctm.E, state.Ctm.F, run.FontName, run.FontSize, h);
    }
}
