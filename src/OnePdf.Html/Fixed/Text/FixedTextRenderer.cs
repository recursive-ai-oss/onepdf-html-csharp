using System.Runtime.CompilerServices;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// Fixed-layout text: the page's text is real text, set in web fonts made of the PDF's own glyph shapes, one line per element in reading order.
/// See <see cref="FixedTextPage"/>.
/// </summary>
internal sealed class FixedTextRenderer : IFixedTextRenderer
{
    /// <summary>The style rules the text nodes rely on; the page emitter puts them in the document's stylesheet.</summary>
    internal const string Css =
        ".t{position:absolute;left:0;top:0;width:0;height:0;margin:0;font-size:0;line-height:0;white-space:pre;transform-origin:0 0;direction:ltr;" +
        "unicode-bidi:bidi-override;font-kerning:none;font-variant-ligatures:none;text-rendering:geometricPrecision}" +
        ".t.r,.u.r{direction:rtl}.u{direction:ltr;unicode-bidi:bidi-override}.tx,.g{display:contents}.f{pointer-events:none}.f .t{pointer-events:auto}.page a.lk{z-index:2147483647}" +
        ".t span[data-g]::before{content:attr(data-g)}.ol{margin:0}.ow{position:absolute;z-index:2147483646;white-space:pre;color:transparent;font-family:sans-serif;transform-origin:0 0}";

    // One renderer serves every page and thread; each page's state lives and dies with the page's context object.
    private readonly ConditionalWeakTable<FixedTextContext, FixedTextPage> _pages = new();

    public FixedTextResult Render(FixedTextContext page, in PdfGlyphRun run, in PdfGraphicsState state, string? fillCss, bool visible) =>
        PageOf(page).Render(run, state, fillCss, visible);

    public MutableNode? Finish(FixedTextContext page)
    {
        MutableNode? node = PageOf(page).Finish();
        _pages.Remove(page);
        return node;
    }

    private FixedTextPage PageOf(FixedTextContext page) => _pages.GetValue(page, static c => new FixedTextPage(c));
}
