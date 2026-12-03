namespace OnePdf.Html;

/// <summary>
/// The pre-pass: replays the page's display list once and records every shown glyph in painting order, with its matrix in page points (y down)
/// and its shape in the page's font table, so that chains of runs and the text layer's glyphs can be matched before the composer asks for anything.
/// </summary>
internal sealed class TextCapture : PdfDevice
{
    // The most glyphs one page may record; beyond it the rest of the page's text is left to the composer's outlines.
    private const int MaxGlyphs = 1_500_000;

    private readonly Dictionary<PdfDictionary, int> _fontByDict = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _fontByName = new(StringComparer.Ordinal);
    private int _barrier;
    private int _annotationDepth;
    private int _skipDepth;
    private int _type3Depth;

    internal List<PageFont> Fonts { get; } = [];

    internal List<CapturedRun> Runs { get; } = [];

    internal List<CapturedGlyph> Glyphs { get; } = [];

    internal bool Truncated { get; private set; }

    internal static TextCapture Run(PdfDisplayList list)
    {
        var c = new TextCapture();
        list.Replay(c, null);
        return c;
    }

    public override void FillPath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => _barrier++;

    public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => _barrier++;

    public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => _barrier++;

    public override void PushClip(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => _barrier++;

    public override void PushTextClip(in PdfGraphicsState state) => _barrier++;

    public override void PopClip() => _barrier++;

    public override void DrawImage(in PdfImage image, in PdfGraphicsState state) => _barrier++;

    public override void PaintShading(PdfShading shading, in PdfGraphicsState state) => _barrier++;

    public override void BeginGroup(in PdfGroupInfo group, in PdfGraphicsState state) => _barrier++;

    public override void EndGroup() => _barrier++;

    public override void BeginSoftMask(in PdfSoftMaskInfo mask, in PdfGraphicsState state)
    {
        _barrier++;
        _skipDepth++;
    }

    public override void EndSoftMask()
    {
        _barrier++;
        if (_skipDepth > 0)
        {
            _skipDepth--;
        }
    }

    public override void BeginType3Glyph(in PdfType3GlyphInfo glyph, in PdfGraphicsState state)
    {
        _barrier++;
        _type3Depth++;
    }

    public override void EndType3Glyph()
    {
        _barrier++;
        if (_type3Depth > 0)
        {
            _type3Depth--;
        }
    }

    public override void BeginAnnotation(in PdfAnnotationInfo annotation)
    {
        _barrier++;
        _annotationDepth++;
    }

    public override void EndAnnotation()
    {
        _barrier++;
        if (_annotationDepth > 0)
        {
            _annotationDepth--;
        }
    }

    public override void ShowGlyphRun(in PdfGlyphRun run, in PdfGraphicsState state)
    {
        if (_skipDepth > 0 || _type3Depth > 0)
        {
            return;
        }

        ReadOnlySpan<PdfGlyph> glyphs = run.Glyphs.Span;
        bool annotation = _annotationDepth > 0;
        bool type3 = run.Font is not null && IsType3(run.Font);
        PageFont font = GetFont(run);

        var r = new CapturedRun
        {
            Index = Runs.Count,
            FirstGlyph = Glyphs.Count,
            GlyphCount = glyphs.Length,
            Barrier = _barrier,
            Annotation = annotation,
            Key = RunKey.From(run, state),
            IsVertical = run.IsVertical,
            Compositing = state.BlendMode + "|" + state.SoftMaskId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        bool decor = run.RenderMode == PdfTextRenderMode.Fill && !type3 && state.FillColor.Space.Kind != PdfColorSpaceKind.Pattern;
        bool room = Glyphs.Count + glyphs.Length <= MaxGlyphs;
        if (!room)
        {
            Truncated = true;
            decor = false;
        }

        for (int i = 0; i < glyphs.Length && room; i++)
        {
            ref readonly PdfGlyph g = ref glyphs[i];
            PdfMatrix m = run.GlyphMatrix(i).Then(state.Ctm);
            GlyphShape? shape = type3 ? null : font.GetShape(g);
            if (shape is null && !type3)
            {
                decor = false;
            }

            if (!m.IsFinite)
            {
                decor = false;
            }

            Glyphs.Add(new CapturedGlyph
            {
                Run = r.Index,
                Font = font.Index,
                Code = g.Code,
                Unicode = g.Unicode,
                Width = g.Width,
                Matrix = m,
                Shape = shape,
            });
        }

        r.Decor = decor;
        Runs.Add(r);
    }

    private PageFont GetFont(in PdfGlyphRun run)
    {
        int index;
        if (run.Font is not null)
        {
            if (!_fontByDict.TryGetValue(run.Font, out index))
            {
                index = Fonts.Count;
                Fonts.Add(new PageFont(index) { Name = run.FontName, BaseFont = run.Font.GetName("BaseFont") });
                _fontByDict[run.Font] = index;
            }
        }
        else if (!_fontByName.TryGetValue(run.FontName, out index))
        {
            index = Fonts.Count;
            Fonts.Add(new PageFont(index) { Name = run.FontName });
            _fontByName[run.FontName] = index;
        }

        return Fonts[index];
    }

    private static bool IsType3(PdfDictionary font) => font.GetName("Subtype") == "Type3";
}
