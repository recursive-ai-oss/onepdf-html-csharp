using System.Text;

namespace OnePdf.Html;

internal sealed partial class FixedComposer
{
    // ---- text -----------------------------------------------------------------------------------------------------------------------

    public override void ShowGlyphRun(in PdfGlyphRun run, in PdfGraphicsState state)
    {
        if (!CountElement())
        {
            return;
        }

        PdfTextRenderMode mode = run.RenderMode;
        bool fillPart = mode is PdfTextRenderMode.Fill or PdfTextRenderMode.FillStroke or PdfTextRenderMode.FillClip or PdfTextRenderMode.FillStrokeClip;
        bool strokePart = mode is PdfTextRenderMode.Stroke or PdfTextRenderMode.FillStroke or PdfTextRenderMode.StrokeClip or PdfTextRenderMode.FillStrokeClip;
        bool clipPart = mode >= PdfTextRenderMode.FillClip;
        bool type3 = run.Font is { } f && f.GetName("Subtype") == "Type3";
        bool drawn = false;
        if (_type3Depth == 0 && !_cv.ForceSvg && _text is not null && _textContext is not null)
        {
            ApplyOpState(state);
            string? css = FixedColors.Css(state.FillColor, state.FillAlpha);
            bool visible = mode == PdfTextRenderMode.Fill && css is not null && !type3;
            DescribeText(_textContext);
            FixedTextResult r = _text.Render(_textContext, run, state, css, visible);
            _textAfter |= r.Detached;
            if (r.Node is not null)
            {
                AppendNode(r.Node.Value);
            }

            drawn = visible && r.DrawnVisibly;
        }

        if (type3 || mode == PdfTextRenderMode.Invisible)
        {
            return;
        }

        if (!(fillPart && !drawn) && !strokePart && !clipPart)
        {
            return;
        }

        PdfPath outlines = GlyphPath(run, state);
        if (outlines.IsEmpty)
        {
            return;
        }

        if (clipPart)
        {
            AppendPath(_textClip, outlines, _out, 2);
            _textClipUsed = true;
        }

        if ((fillPart && !drawn) || strokePart)
        {
            // The outlines are in output space of the display list already, so they are drawn with an identity matrix and the stroke width is scaled by hand.
            PdfMatrix ctm = state.Ctm;
            double scale = Math.Sqrt(Math.Abs(ctm.Determinant));
            PdfGraphicsState flat = state with { Ctm = PdfMatrix.Identity, LineWidth = state.LineWidth * scale };
            EmitPath(outlines, false, flat, fillPart && !drawn, strokePart);
        }
    }

    /// <summary>All glyph outlines of a run in one path, transformed to the space the display list is in.</summary>
    private static PdfPath GlyphPath(in PdfGlyphRun run, in PdfGraphicsState state)
    {
        ReadOnlySpan<PdfGlyph> glyphs = run.Glyphs.Span;
        var verbs = new List<byte>();
        var pts = new List<double>();
        for (int i = 0; i < glyphs.Length; i++)
        {
            PdfPath o = glyphs[i].Outline;
            if (o.IsEmpty)
            {
                continue;
            }

            PdfMatrix gm = run.GlyphMatrix(i).Then(state.Ctm);
            if (!gm.IsFinite)
            {
                continue;
            }

            ReadOnlySpan<byte> v = o.VerbBytes.Span;
            ReadOnlySpan<double> p = o.Points.Span;
            int pi = 0;
            foreach (byte verb in v)
            {
                int count = verb switch { (byte)PdfPathVerb.Move or (byte)PdfPathVerb.Line => 1, (byte)PdfPathVerb.Curve => 3, _ => 0 };
                if (pi + (count * 2) > p.Length)
                {
                    break;
                }

                verbs.Add(verb);
                for (int j = 0; j < count; j++)
                {
                    (double x, double y) = gm.Transform(p[pi], p[pi + 1]);
                    pts.Add(x);
                    pts.Add(y);
                    pi += 2;
                }
            }
        }

        return new PdfPath(verbs.ToArray(), pts.ToArray());
    }

    // ---- images ---------------------------------------------------------------------------------------------------------------------

    public override void DrawImage(in PdfImage image, in PdfGraphicsState state)
    {
        if (!CountElement())
        {
            return;
        }

        PdfMatrix m = state.Ctm.Then(_out);
        if (!m.IsFinite)
        {
            return;
        }

        ApplyOpState(state);
        string? stencilColor = null;
        bool stencil = image.Dictionary.GetBool("ImageMask") || image.Dictionary.GetBool("IM");
        if (stencil)
        {
            if (_colorOverride is not null)
            {
                stencilColor = _colorOverride;
            }
            else if (state.FillColor.Pattern is not null)
            {
                RasterFallback(UnitSquareBounds(m), "image mask painted with a pattern");
                return;
            }
            else
            {
                stencilColor = FixedColors.HexColor(FixedColors.ToRgb(state.FillColor));
            }
        }

        FixedImages.Result res = FixedImages.Get(_s, image, stencilColor, _s.PxPerPt, _s.Emit.CancellationToken);
        if (res.Url is null)
        {
            if (res.Fail is not null && res.Fail != "asset limit" && res.Fail != "image over a limit" && res.Fail != "unusable image")
            {
                RasterFallback(UnitSquareBounds(m), res.Fail);
            }

            return;
        }

        // The image's top row lies at y = 1 of the unit square. The picture is defined once per page and drawn with a use element.
        PdfMatrix t = new PdfMatrix(1, 0, 0, -1, 0, 1).Then(m);
        string imageId;
        // The id is made from the file's content, so a picture several pages use is defined once in a document.
        if (!_s.ObjectDefs.TryGetValue((res.Key!, "image"), out string? known))
        {
            imageId = "h" + res.Key;
            _s.ObjectDefs[(res.Key!, "image")] = imageId;
            _s.Defs.Append("<image id=\"").Append(imageId).Append("\" href=\"").Append(res.Url).Append("\" width=\"1\" height=\"1\" preserveAspectRatio=\"none\"/>");
        }
        else
        {
            imageId = known;
        }

        EnsureSeg();
        StringBuilder sb = _cv.Seg;
        sb.Append("<use href=\"#").Append(imageId).Append("\" transform=\"").Append(Matrix(t, 3)).Append('"');
        double shown = Math.Sqrt((m.A * m.A) + (m.B * m.B));
        if (!stencil && !image.Dictionary.GetBool("Interpolate") && !image.Dictionary.GetBool("I") && shown > res.Width * 2.5)
        {
            sb.Append(" style=\"image-rendering:pixelated\"");
        }

        if (state.FillAlpha < 0.9995)
        {
            sb.Append(" opacity=\"");
            FixedColors.AppendNum(sb, state.FillAlpha, 3);
            sb.Append('"');
        }

        sb.Append("/>");
    }

    private static PdfBounds UnitSquareBounds(in PdfMatrix m) => m.TransformBounds(new PdfBounds(0, 0, 1, 1));
}
