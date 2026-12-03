using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>What a text renderer needs to know about the page being written.</summary>
internal sealed class FixedTextContext
{
    internal FixedTextContext(EmitContext emit, double pxPerPt)
    {
        Emit = emit;
        PxPerPt = pxPerPt;
    }

    /// <summary>The page's emit context (assets, diagnostics, options).</summary>
    internal EmitContext Emit { get; }

    /// <summary>The page analysis: the text layer and the display list.</summary>
    internal PdfHtmlPageAnalysis Analysis => Emit.Analysis;

    internal HtmlBuilder Builder => Emit.Builder;

    /// <summary>CSS pixels per point of the display list, zoom included. Every coordinate the composer writes is in CSS pixels of the page box.</summary>
    internal double PxPerPt { get; }

    internal double PageWidthPt => Analysis.Width;

    internal double PageHeightPt => Analysis.Height;

    /// <summary>
    /// Set by a composer that stacks its layers with z-index: text then lives in one container in reading order and takes its place in the painting order
    /// from <see cref="Z"/>. False: every visible run is written in place, where it is painted.
    /// </summary>
    internal bool SupportsDetach { get; set; }

    /// <summary>The z-index a run painted now takes: odd, between the layers the composer has written so far and the next one.</summary>
    internal int Z { get; set; }

    /// <summary>True while a clip that is not a plain rectangle, a group, a blend mode or a soft mask encloses the run, so its text has to stay inside that frame.</summary>
    internal bool InFrame { get; set; }

    /// <summary>The page-pixel bounds of the rectangular clips enclosing the run (their intersection), or null when none does.</summary>
    internal PdfBounds? ClipBoundsPx { get; set; }
}

/// <summary>The outcome of one glyph run.</summary>
/// <param name="Node">
/// A node to append at this point of the painting order, positioned absolutely in the page box (origin top-left), or null.
/// </param>
/// <param name="Detached">
/// True when the run's text went into the renderer's own container (returned by <c>Finish</c>), so the composer must start a new layer for vector
/// content it adds after this run: the text's z-index lies between the layers.
/// </param>
/// <param name="DrawnVisibly">
/// True when the run is visible on the page through <paramref name="Node"/> or through a node returned for an earlier run of the
/// same chain, so the composer draws nothing for it. False when the composer must draw the run's outlines itself.
/// </param>
internal readonly record struct FixedTextResult(MutableNode? Node, bool DrawnVisibly, bool Detached = false);

/// <summary>
/// Turns glyph runs into real, selectable text. The composer calls it for every glyph run of the page content in painting order (not for runs
/// inside a Type 3 glyph procedure or a pattern cell), and puts the returned node where the run was painted, inside whatever clip, group or soft
/// mask is active. The renderer never applies clips, alpha or blend modes itself.
/// </summary>
internal interface IFixedTextRenderer
{
    /// <summary>
    /// Shows one run. The matrix of glyph <c>i</c> in page points (y down) is <c>run.GlyphMatrix(i).Then(state.Ctm)</c>.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="run">The run.</param>
    /// <param name="state">The graphics state at the run.</param>
    /// <param name="fillCss">The fill colour as CSS, alpha included, or null when the fill is a pattern or has no CSS form.</param>
    /// <param name="visible">
    /// False when the composer draws the visible shapes itself (render modes 1 and 2 and the clipping modes, Type 3 fonts, pattern fills) or
    /// the run is invisible (mode 3): write transparent, selectable text only.
    /// </param>
    FixedTextResult Render(FixedTextContext page, in PdfGlyphRun run, in PdfGraphicsState state, string? fillCss, bool visible);

    /// <summary>Called once after the last item of the page. The returned node, if any, becomes the last child of the page box (on top).</summary>
    MutableNode? Finish(FixedTextContext page);
}

/// <summary>
/// The renderer used until a real one is installed: it draws nothing as text, so the composer draws every glyph as an outline and the
/// emitter lays the page's words over it as transparent text.
/// </summary>
internal sealed class OutlineTextRenderer : IFixedTextRenderer
{
    public FixedTextResult Render(FixedTextContext page, in PdfGlyphRun run, in PdfGraphicsState state, string? fillCss, bool visible) =>
        new(null, false);

    public MutableNode? Finish(FixedTextContext page) => null;
}
