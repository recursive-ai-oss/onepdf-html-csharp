using System.Globalization;
using System.Text;
using OneFont;
using OnePdf.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// The text renderer's state for one page. The page's text is written once, as real text: spans of the extracted Unicode in web fonts whose character map
/// leads each character (or run of characters, for ligatures and clusters) to the glyph shape the PDF drew. The lines are in the text layer's reading order,
/// inside one container that is not a stacking context, and every line carries a z-index from the composer, so painting order comes from stacking and
/// selecting and copying follow reading order. A glyph the extraction has no text for is mapped to a private-use character that is neither selected nor read.
/// Text that is not painted by the text itself (invisible, stroked, clipping, Type 3, pattern-filled) is written as transparent text in a font that only
/// carries the advances. Text under a frame the composer cannot lift out (a soft mask, a group, a blend mode) is written in that frame.
/// </summary>
internal sealed class FixedTextPage
{
    // The longest run of characters one glyph may stand for; longer texts (an ActualText over a paragraph) are not ligatures any more.
    internal const int MaxSequence = 64;

    private readonly record struct SpanStyle(string Family, double Size, string? Color, double V, int Anchor = 0, bool NotText = false);

    private enum Kind
    {
        Single,
        Sequence,
        Private,
    }

    /// <summary>One piece of a line: a glyph with its text, or a space the extraction has between two words.</summary>
    private sealed class Ent
    {
        internal CapturedGlyph? Glyph;
        internal string? Text;
        internal int Font;
        internal bool Synthetic;
        internal bool Ghost;
        internal int Target = -1;

        /// <summary>A glyph the page's text layer has no word for (an annotation appearance, a glyph drawn twice, the glyphs of a page whose text was recognised).</summary>
        internal bool Orphan;

        /// <summary>Not zero for a glyph of a word whose direction is the opposite of its line's: the word's number.</summary>
        internal int UnitId;
        internal bool UnitRtl;

        /// <summary>The word the glyph belongs to, counted over the page.</summary>
        internal int Word;
    }

    /// <summary>The entries of one line (or of one run of unmatched glyphs) that go to the same place.</summary>
    private sealed class Piece
    {
        internal readonly List<Ent> Ents = [];
        internal bool Rtl;
        internal bool Vertical;
        internal int Target = -1;
    }

    /// <summary>One web font of visible text: glyph shapes of one PDF font that its characters can lead to without clashing.</summary>
    private sealed class Variant
    {
        internal int Id;
        internal int Font;
        internal Kind Kind;
        internal bool Rtl;
        internal string Family = string.Empty;
        internal readonly SortedDictionary<int, GlyphShape> Singles = [];
        internal readonly SortedDictionary<string, (int[] Cps, GlyphShape Shape)> Sequences = new(StringComparer.Ordinal);
        internal readonly List<GlyphShape> Shapes = [];
        internal readonly HashSet<GlyphShape> ShapeSet = new(ReferenceEqualityComparer.Instance);

        internal void Use(GlyphShape s)
        {
            if (ShapeSet.Add(s))
            {
                Shapes.Add(s);
            }
        }
    }

    private readonly FixedTextContext _ctx;
    private readonly TextCapture _cap;
    private readonly Dictionary<RunKey, Queue<int>> _byKey = [];
    private readonly List<MutableNode> _shells = [];
    private readonly string _prefix;
    private readonly List<Variant> _variants = [];
    private readonly Dictionary<(int Font, Kind Kind, bool Rtl), List<Variant>> _variantsOf = [];
    private readonly Dictionary<int, GlyphShape> _spaceShapes = [];
    private readonly HashSet<string> _privateFamilies = [];
    private readonly Dictionary<int, Dictionary<int, Dictionary<int, int>>> _charAdvances = [];
    private readonly Dictionary<int, Dictionary<int, int>> _ghostAdvance = [];
    private Dictionary<(long, long), List<int>>? _grid;
    private HashSet<int>? _taken;
    private CapturedRun? _lastShellRun;
    private bool _finished;
    private int _units;
    private int _words;
    private readonly bool _css;
    private readonly Dictionary<int, string> _cssClasses = [];
    private readonly HashSet<int> _ghostFonts = [];

    internal FixedTextPage(FixedTextContext ctx)
    {
        _ctx = ctx;
        _prefix = "p" + (ctx.Analysis.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        _cap = TextCapture.Run(ctx.Analysis.DisplayList);
        _css = ctx.Emit.Options.Fonts == PdfHtmlFontMode.CssFamilies;
        foreach (CapturedRun r in _cap.Runs)
        {
            if (r.Decor)
            {
                for (int i = 0; i < r.GlyphCount; i++)
                {
                    CapturedGlyph g = _cap.Glyphs[r.FirstGlyph + i];
                    if (g.Shape is { Blank: false } && LineFrame.Create(g.Matrix, 1) is null)
                    {
                        r.Decor = false;
                        break;
                    }
                }
            }

            if (!_byKey.TryGetValue(r.Key, out Queue<int>? q))
            {
                _byKey[r.Key] = q = new Queue<int>();
            }

            q.Enqueue(r.Index);
        }
    }

    // ---------------------------------------------------------------- the composer's calls

    internal FixedTextResult Render(in PdfGlyphRun run, in PdfGraphicsState state, string? fillCss, bool visible)
    {
        if (!_byKey.TryGetValue(RunKey.From(run, state), out Queue<int>? q) || q.Count == 0)
        {
            return new FixedTextResult(null, false);
        }

        CapturedRun cr = _cap.Runs[q.Dequeue()];
        cr.Called = true;
        cr.FillCss = fillCss;
        cr.Visible = visible && fillCss is not null && cr.Decor;
        cr.Z = _ctx.SupportsDetach ? _ctx.Z : 0;
        if (!cr.Visible)
        {
            return new FixedTextResult(null, false);
        }

        if (_ctx.SupportsDetach && !_ctx.InFrame && InsideClip(cr))
        {
            cr.Shell = -1;
            _lastShellRun = null;
            return new FixedTextResult(null, true, true);
        }

        // The text has to stay inside its frame: a shell goes where the run is painted, and runs that nothing separates share it.
        CapturedRun? last = _lastShellRun;
        bool join = last is not null && !cr.IsVertical && !last.IsVertical && last.Barrier == cr.Barrier && last.Annotation == cr.Annotation
            && string.Equals(last.Compositing, cr.Compositing, StringComparison.Ordinal);
        _lastShellRun = cr;
        if (join)
        {
            cr.Shell = last!.Shell;
            return new FixedTextResult(null, true);
        }

        MutableNode shell = _ctx.Builder.Element("div", ("class", "g"));
        _shells.Add(shell);
        cr.Shell = _shells.Count - 1;
        return new FixedTextResult(shell, true);
    }

    /// <summary>Whether the rectangular clips around a run leave all of its text visible, so the clip can be left out when the text is lifted out of it.</summary>
    private bool InsideClip(CapturedRun cr)
    {
        if (_ctx.ClipBoundsPx is not { } clip)
        {
            return true;
        }

        double f = _ctx.PxPerPt;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, em = 0;
        for (int i = 0; i < cr.GlyphCount; i++)
        {
            CapturedGlyph g = _cap.Glyphs[cr.FirstGlyph + i];
            PdfMatrix m = g.Matrix;
            double x = m.E * f;
            double y = m.F * f;
            minX = Math.Min(minX, x);
            double size = Math.Sqrt((m.A * m.A) + (m.B * m.B)) * f;
            maxX = Math.Max(maxX, x + (size * Math.Max(g.Width, 0.3)));
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
            em = Math.Max(em, Math.Sqrt((m.C * m.C) + (m.D * m.D)) * f);
        }

        if (minX > maxX)
        {
            return true;
        }

        double margin = 0.25 * em;
        double top = Math.Min(clip.Top, clip.Bottom);
        double bottom = Math.Max(clip.Top, clip.Bottom);
        return minX - margin >= clip.Left && maxX + margin <= clip.Right && minY - margin >= top && maxY + margin <= bottom;
    }

    internal MutableNode? Finish()
    {
        if (_finished)
        {
            return null;
        }

        _finished = true;
        HtmlBuilder b = _ctx.Builder;
        MutableNode container = b.Element("div", ("class", "tx"));
        MutableNode style = b.Add(container, "style");

        var pieces = new List<Piece>();
        PdfPageText layer = _ctx.Analysis.TextLayer;
        bool recognised = _ctx.Analysis.Text.Origin == PdfHtmlTextOrigin.Recognized;
        List<Piece>? lines = recognised ? null : CollectLines(layer);
        if (lines is null)
        {
            WordOverlay(container);
        }
        else
        {
            pieces.AddRange(lines);
        }

        AddOrphans(pieces);
        CountAdvances(pieces);
        foreach (Piece p in pieces)
        {
            EmitPiece(p, p.Target >= 0 ? _shells[p.Target] : container, p.Target < 0);
        }

        var css = new StringBuilder();
        foreach (Variant v in _variants)
        {
            AddFace(css, v.Family, BuildVariantFont(v), v.Kind == Kind.Private);
        }

        foreach ((int font, Dictionary<int, int> table) in _ghostAdvance)
        {
            if (_ghostFonts.Contains(font))
            {
                AddFace(css, GhostFamily(font), BuildGhostFont(table), false);
            }
        }

        foreach ((int font, string cls) in _cssClasses)
        {
            css.Append('.').Append(cls).Append('{').Append(CssFont(_cap.Fonts[font].Name)).Append('}');
        }

        b.AddText(style, css.ToString());
        return container;
    }

    private string CssClass(int font)
    {
        if (!_cssClasses.TryGetValue(font, out string? c))
        {
            _cssClasses[font] = c = _prefix + "c" + font.ToString(CultureInfo.InvariantCulture);
        }

        return c;
    }

    /// <summary>The CSS font declarations for a PDF font name: a family stack from the name, weight and style.</summary>
    private static string CssFont(string pdfName)
    {
        string name = pdfName;
        int plus = name.IndexOf('+', StringComparison.Ordinal);
        if (plus == 6)
        {
            name = name[7..];
        }

        bool Has(params string[] parts) => parts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
        bool bold = Has("Bold", "Black", "Heavy", "Semibold", "Demi");
        bool italic = Has("Italic", "Oblique", "Slanted");
        string generic = Has("Courier", "Mono", "Consolas", "Menlo", "Typewriter") ? "monospace"
            : !Has("Sans", "Arial", "Helvetica", "Calibri", "Verdana", "Tahoma", "Gothic", "Segoe", "Roboto", "Frutiger", "Univers")
              && Has("Times", "Serif", "Georgia", "Garamond", "Palatino", "Book", "Minion", "Cambria", "Roman", "Century", "Mincho", "Song", "Ming") ? "serif"
            : "sans-serif";
        string family = generic switch
        {
            "monospace" => "\"Courier New\",Courier,monospace",
            "serif" => "\"Times New Roman\",Times,serif",
            _ => "Helvetica,Arial,sans-serif",
        };
        return "font-family:" + family + (bold ? ";font-weight:700" : string.Empty) + (italic ? ";font-style:italic" : string.Empty);
    }

    private string GhostFamily(int font) => _prefix + "g" + font.ToString(CultureInfo.InvariantCulture);

    private void AddFace(StringBuilder css, string family, byte[]? woff2, bool noSelect)
    {
        if (woff2 is null)
        {
            return;
        }

        string? url = _ctx.Emit.Assets.Add("font/woff2", "woff2", woff2);
        if (url is null)
        {
            _ctx.Emit.Report(PdfSeverity.Warning, "asset-limit", "a web font was left out: the page has reached the asset limit");
            return;
        }

        css.Append("@font-face{font-family:").Append(family).Append(";src:url(\"").Append(url).Append("\") format(\"woff2\")}.")
            .Append(family).Append("{font-family:").Append(family).Append(noSelect ? ";user-select:none" : string.Empty).Append('}');
    }

    // ---------------------------------------------------------------- fonts of the visible text

    private Variant NewVariant(int font, Kind kind, bool rtl)
    {
        var v = new Variant { Id = _variants.Count, Font = font, Kind = kind, Rtl = rtl };
        v.Family = _prefix + "f" + v.Id.ToString(CultureInfo.InvariantCulture);
        _variants.Add(v);
        if (!_variantsOf.TryGetValue((font, kind, rtl), out List<Variant>? list))
        {
            _variantsOf[(font, kind, rtl)] = list = [];
        }

        list.Add(v);
        if (kind == Kind.Private)
        {
            _privateFamilies.Add(v.Family);
        }

        return v;
    }

    private List<Variant> VariantsOf(int font, Kind kind, bool rtl) =>
        _variantsOf.TryGetValue((font, kind, rtl), out List<Variant>? list) ? list : [];

    /// <summary>The font in which a character leads to this shape. A character that leads to another shape in every font so far gets a font of its own.</summary>
    private Variant ForSingle(int font, bool rtl, int cp, GlyphShape shape)
    {
        int key = rtl ? Mirror(cp) : cp;
        Variant? v = null;
        foreach (Variant c in VariantsOf(font, Kind.Single, rtl))
        {
            if (!c.Singles.TryGetValue(key, out GlyphShape? existing) || ReferenceEquals(existing, shape))
            {
                v = c;
                break;
            }
        }

        v ??= NewVariant(font, Kind.Single, rtl);
        v.Singles[key] = shape;
        v.Use(shape);
        return v;
    }

    private Variant ForSequence(int font, bool rtl, int[] cps, GlyphShape shape)
    {
        int[] key = rtl ? cps.Select(Mirror).ToArray() : cps;
        string id = string.Join(',', key);
        Variant? v = null;
        foreach (Variant c in VariantsOf(font, Kind.Sequence, rtl))
        {
            if (!c.Sequences.TryGetValue(id, out (int[] Cps, GlyphShape Shape) existing) || ReferenceEquals(existing.Shape, shape))
            {
                v = c;
                break;
            }
        }

        v ??= NewVariant(font, Kind.Sequence, rtl);
        v.Sequences[id] = (key, shape);
        v.Use(shape);
        return v;
    }

    private Variant ForPrivate(int font, GlyphShape shape)
    {
        Variant v = VariantsOf(font, Kind.Private, false).FirstOrDefault() ?? NewVariant(font, Kind.Private, false);
        v.Singles[shape.Character] = shape;
        v.Use(shape);
        return v;
    }

    private GlyphShape SpaceShape(int font)
    {
        if (!_spaceShapes.TryGetValue(font, out GlyphShape? s))
        {
            _spaceShapes[font] = s = new GlyphShape(font, -1, null, SpaceAdvance(font), true);
        }

        return s;
    }

    /// <summary>The font that carries the space between two words: the one the word before it is in, when that can map a space.</summary>
    private Variant ForSpace(Variant? previous, int font, bool rtl)
    {
        if (previous is { Kind: Kind.Single })
        {
            if (previous.Singles.ContainsKey(' '))
            {
                return previous;
            }

            previous.Singles[' '] = SpaceShape(font);
            previous.Use(SpaceShape(font));
            return previous;
        }

        foreach (Variant c in VariantsOf(font, Kind.Single, rtl))
        {
            if (c.Singles.ContainsKey(' '))
            {
                return c;
            }
        }

        return ForSingle(font, rtl, ' ', SpaceShape(font));
    }

    /// <summary>The character a mirrored (right-to-left) run looks up for a character that has a mirror image; a browser swaps them before it reaches the font.</summary>
    private static int Mirror(int cp) => cp switch
    {
        '(' => ')',
        ')' => '(',
        '[' => ']',
        ']' => '[',
        '{' => '}',
        '}' => '{',
        '<' => '>',
        '>' => '<',
        0xAB => 0xBB,
        0xBB => 0xAB,
        0x2039 => 0x203A,
        0x203A => 0x2039,
        0x2045 => 0x2046,
        0x2046 => 0x2045,
        0x207D => 0x207E,
        0x207E => 0x207D,
        0x208D => 0x208E,
        0x208E => 0x208D,
        0x2264 => 0x2265,
        0x2265 => 0x2264,
        0x2208 => 0x220B,
        0x220B => 0x2208,
        0x2329 => 0x232A,
        0x232A => 0x2329,
        0x3008 => 0x3009,
        0x3009 => 0x3008,
        0x300A => 0x300B,
        0x300B => 0x300A,
        0x300C => 0x300D,
        0x300D => 0x300C,
        0x300E => 0x300F,
        0x300F => 0x300E,
        0x3010 => 0x3011,
        0x3011 => 0x3010,
        _ => cp,
    };

    /// <summary>Characters a browser draws nothing for or treats specially in running text, and code points no font can map (noncharacters, beyond U+10FFFF); a glyph with one of them as its text is mapped privately instead.</summary>
    internal static bool Unsafe(int cp) =>
        cp < 0x20 || (cp >= 0x7F && cp < 0xA0) || cp == 0xAD || cp == 0x34F || cp == 0x61C || cp == 0x115F || cp == 0x1160 || cp == 0x17B4 || cp == 0x17B5
        || (cp >= 0x180B && cp <= 0x180F) || (cp >= 0x200B && cp <= 0x200F) || (cp >= 0x2028 && cp <= 0x202E) || (cp >= 0x2060 && cp <= 0x206F)
        || cp == 0x3164 || (cp >= 0xFE00 && cp <= 0xFE0F) || cp == 0xFEFF || cp == 0xFFA0 || (cp >= 0xFFF0 && cp <= 0xFFFB) || cp == 0xFFFD
        || (cp >= 0xE0000 && cp <= 0xE0FFF) || (cp >= 0xD800 && cp <= 0xDFFF)
        || (cp >= 0xFDD0 && cp <= 0xFDEF) || (cp & 0xFFFE) == 0xFFFE || cp > 0x10FFFF;

    internal static int[]? Characters(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var cps = new List<int>(text.Length);
        foreach (Rune r in text.EnumerateRunes())
        {
            if (Unsafe(r.Value) || cps.Count >= MaxSequence)
            {
                return null;
            }

            cps.Add(r.Value);
        }

        return cps.ToArray();
    }

    private byte[]? BuildVariantFont(Variant v) =>
        BuildFont(v.Shapes, v.Singles, v.Sequences.Values, _ctx.Emit.Document.Notices.NoticeFor(_cap.Fonts[v.Font].BaseFont));

    /// <summary>A WOFF2 font of the given shapes, reached by the characters (and character sequences, written as ligatures) mapped to them.</summary>
    internal static byte[]? BuildFont(IEnumerable<GlyphShape> shapes, IEnumerable<KeyValuePair<int, GlyphShape>> singles, IEnumerable<(int[] Cps, GlyphShape Shape)> sequences, FontNotice? notice = null)
    {
        var fb = new FontBuilder(1000) { FamilyName = "Page", Ascent = 500, Descent = -500 };
        var ids = new Dictionary<GlyphShape, int>(ReferenceEqualityComparer.Instance);
        foreach (GlyphShape s in shapes)
        {
            ids[s] = fb.AddGlyph(s.Outline, ClampAdvance(s.Advance));
        }

        foreach ((int cp, GlyphShape s) in singles)
        {
            fb.Map(cp, ids[s]);
        }

        foreach ((int[] cps, GlyphShape s) in sequences)
        {
            fb.MapSequence(cps, ids[s]);
        }

        byte[] sfnt = fb.Build();
        return WebFont.ToWoff2(notice is null ? sfnt : SfntNames.WithNotice(sfnt, notice));
    }

    /// <summary>
    /// A width in a broken PDF can be any number; the font's glyph programs store an advance in 16 bits, so one beyond 32 em would fail the whole font.
    /// Such a width is cut to that bound (no real glyph is wider).
    /// </summary>
    private static int ClampAdvance(int advance) => Math.Clamp(advance, -32_000, 32_000);

    private static byte[]? BuildGhostFont(Dictionary<int, int> table)
    {
        var fb = new FontBuilder(1000) { FamilyName = "Text", Ascent = 500, Descent = -500 };
        var glyphByAdvance = new SortedDictionary<int, int>();
        foreach (int adv in table.Values.Distinct().Order())
        {
            glyphByAdvance[adv] = fb.AddGlyph(null, ClampAdvance(adv));
        }

        foreach ((int cp, int adv) in table.OrderBy(static kv => kv.Key))
        {
            fb.Map(cp, glyphByAdvance[adv]);
        }

        return WebFont.ToWoff2(fb.Build());
    }

    // ---------------------------------------------------------------- lines of text

    private bool IsVisible(CapturedGlyph g)
    {
        CapturedRun r = _cap.Runs[g.Run];
        return r.Called && r.Visible && g.Shape is not null;
    }

    private int TargetOf(CapturedGlyph g) => IsVisible(g) ? _cap.Runs[g.Run].Shell : -1;

    private Ent MakeEnt(CapturedGlyph g, string? text) =>
        new() { Glyph = g, Text = text, Font = g.Font, Ghost = !IsVisible(g), Target = TargetOf(g) };

    private List<Piece>? CollectLines(PdfPageText layer)
    {
        IReadOnlyList<PdfTextGlyph> glyphs = layer.Glyphs;
        var pieces = new List<Piece>();
        int matched = 0;
        int missing = 0;
        IndexGlyphs();
        foreach (PdfTextBlock block in layer.Blocks)
        {
            foreach (PdfTextLine line in block.Lines)
            {
                bool rtl = line.Direction == PdfTextDirection.RightToLeft && !line.IsVertical;
                var ents = new List<Ent>();
                Ent? previous = null;
                foreach (PdfTextWord word in line.Words)
                {
                    List<Ent> wordEnts = WordEntries(word, glyphs, rtl, ref matched, ref missing);
                    if (wordEnts.Count == 0)
                    {
                        continue;
                    }

                    if (previous is not null)
                    {
                        ents.Add(new Ent { Text = " ", Font = previous.Font, Synthetic = true, Ghost = previous.Ghost, Target = previous.Target });
                    }

                    ents.AddRange(wordEnts);
                    previous = wordEnts[^1];
                }

                // Vertical writing is a property of the glyphs' runs: a line the extraction did not call vertical can still stack its glyphs downward.
                bool vertical = line.IsVertical || StacksDownward(ents);
                SplitByTarget(ents, rtl && !vertical, vertical, pieces);
            }
        }

        // The glyph numbering of the extraction must agree with the replay; if it does not, the words' own boxes are the fallback.
        if (matched == 0 || missing * 20 > matched + missing)
        {
            if (matched + missing > 0)
            {
                _ctx.Emit.Report(PdfSeverity.Info, "text-unmatched", "the page's glyphs could not be matched to its drawing; its text is placed word by word");
            }

            _taken?.Clear();
            return null;
        }

        return pieces;
    }

    /// <summary>Whether a line's glyphs follow each other along the page's y axis rather than the x axis (a vertical column the file draws one glyph at a time).</summary>
    private static bool StacksDownward(List<Ent> ents)
    {
        int steps = 0;
        int down = 0;
        CapturedGlyph? previous = null;
        foreach (Ent e in ents)
        {
            if (e.Glyph is null)
            {
                continue;
            }

            if (previous is not null)
            {
                steps++;
                double dx = Math.Abs(e.Glyph.Matrix.E - previous.Matrix.E);
                double dy = Math.Abs(e.Glyph.Matrix.F - previous.Matrix.F);
                if (dy > 2 * dx && dy > 0.3 * Math.Sqrt((e.Glyph.Matrix.C * e.Glyph.Matrix.C) + (e.Glyph.Matrix.D * e.Glyph.Matrix.D)))
                {
                    down++;
                }
            }

            previous = e.Glyph;
        }

        return steps >= 2 && down * 3 >= steps * 2;
    }

    private static void SplitByTarget(List<Ent> ents, bool rtl, bool vertical, List<Piece> into)
    {
        Piece? cur = null;
        foreach (Ent e in ents)
        {
            if (cur is null || (!e.Synthetic && e.Target != cur.Target))
            {
                cur = new Piece { Rtl = rtl, Vertical = vertical, Target = e.Target };
                into.Add(cur);
            }

            cur.Ents.Add(e);
        }
    }

    // Glyphs the page draws that no word of the text layer has: duplicates the extraction collapsed, annotation appearances, text it left out. They are
    // drawn like any other and mapped privately, so nothing is selected or read for them.
    private void AddOrphans(List<Piece> pieces)
    {
        foreach (CapturedRun r in _cap.Runs)
        {
            if (!r.Called || !r.Visible)
            {
                continue;
            }

            Piece? piece = null;
            for (int i = 0; i < r.GlyphCount; i++)
            {
                int gi = r.FirstGlyph + i;
                CapturedGlyph g = _cap.Glyphs[gi];
                if ((_taken is not null && _taken.Contains(gi)) || g.Shape is not { Blank: false })
                {
                    continue;
                }

                piece ??= new Piece { Vertical = r.IsVertical, Target = r.Shell };
                Ent orphan = MakeEnt(g, null);
                orphan.Orphan = true;
                piece.Ents.Add(orphan);
            }

            if (piece is not null)
            {
                pieces.Add(piece);
            }
        }
    }

    // Page text and drawing both come from the same interpreter, so a glyph the extraction kept sits where the replay drew it: the two are matched by
    // where the glyph's origin is, the nearest unclaimed one within a point winning.
    private void IndexGlyphs()
    {
        _grid = [];
        _taken = [];
        for (int i = 0; i < _cap.Glyphs.Count; i++)
        {
            CapturedGlyph g = _cap.Glyphs[i];
            if (_cap.Runs[g.Run].Annotation || !double.IsFinite(g.Matrix.E) || !double.IsFinite(g.Matrix.F))
            {
                continue;
            }

            var cell = (CellOf(g.Matrix.E), CellOf(g.Matrix.F));
            if (!_grid.TryGetValue(cell, out List<int>? list))
            {
                _grid[cell] = list = [];
            }

            list.Add(i);
        }
    }

    private static long CellOf(double v) => (long)Math.Floor(Math.Clamp(v, -1e9, 1e9));

    private CapturedGlyph? Match(PdfTextGlyph tg)
    {
        double x = tg.Matrix.E;
        double y = _ctx.PageHeightPt - tg.Matrix.F;
        if (_grid is null || _taken is null || !double.IsFinite(x) || !double.IsFinite(y))
        {
            return null;
        }

        int best = -1;
        double bestDistance = 1.0;
        long cx = CellOf(x);
        long cy = CellOf(y);
        for (long dx = -1; dx <= 1; dx++)
        {
            for (long dy = -1; dy <= 1; dy++)
            {
                if (!_grid.TryGetValue((cx + dx, cy + dy), out List<int>? list))
                {
                    continue;
                }

                foreach (int gi in list)
                {
                    if (_taken.Contains(gi))
                    {
                        continue;
                    }

                    CapturedGlyph g = _cap.Glyphs[gi];
                    double d = Math.Abs(g.Matrix.E - x) + Math.Abs(g.Matrix.F - y);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = gi;
                    }
                }
            }
        }

        if (best < 0)
        {
            return null;
        }

        _taken.Add(best);
        return _cap.Glyphs[best];
    }

    private List<Ent> WordEntries(PdfTextWord word, IReadOnlyList<PdfTextGlyph> glyphs, bool lineRtl, ref int matched, ref int missing)
    {
        var visual = new List<Ent>();
        _words++;
        foreach (int gi in word.GlyphIndices)
        {
            if (gi < 0 || gi >= glyphs.Count)
            {
                continue;
            }

            PdfTextGlyph tg = glyphs[gi];
            CapturedGlyph? cg = Match(tg);
            if (cg is null)
            {
                missing++;
                continue;
            }

            matched++;
            string text = Clean(tg.Text);
            Ent e = MakeEnt(cg, text.Length == 0 ? null : text);
            e.Word = _words;
            if (e.Text is null && e.Ghost)
            {
                continue;
            }

            visual.Add(e);
        }

        // DOM order is the word's logical order: the glyphs run in visual order, so a right-to-left word is turned round when that is what
        // makes the glyph texts spell the word.
        string forward = string.Concat(visual.Select(static e => e.Text));
        bool wordRtl = false;
        if (forward != word.Text)
        {
            var reversed = new List<Ent>(visual);
            reversed.Reverse();
            string backward = string.Concat(reversed.Select(static e => e.Text));
            if (backward == word.Text || (lineRtl && forward != word.Text))
            {
                visual = reversed;
                wordRtl = true;
            }
        }

        // A word that runs the other way from its line is written as a unit of its own: a span that sets its direction and keeps its glyphs in order.
        if (wordRtl != lineRtl && visual.Count > 1)
        {
            int id = ++_units;
            foreach (Ent e in visual)
            {
                e.UnitId = id;
                e.UnitRtl = wordRtl;
            }
        }

        return visual;
    }

    private static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (Rune r in text.EnumerateRunes())
        {
            sb.Append(r.Value < 0x20 || (r.Value >= 0x7F && r.Value < 0xA0) || r.Value == 0x2028 || r.Value == 0x2029 ? " " : r.ToString());
        }

        return sb.ToString();
    }

    // ---------------------------------------------------------------- advances of the transparent text

    private void CountAdvances(List<Piece> pieces)
    {
        foreach (Piece p in pieces)
        {
            foreach (Ent e in p.Ents)
            {
                if (!e.Ghost && !_css)
                {
                    continue;
                }

                Dictionary<int, Dictionary<int, int>> table = FontTable(e.Font);
                if (e.Glyph is null || e.Text is null)
                {
                    continue;
                }

                int adv = AdvanceOf(e.Glyph);
                var runes = new List<int>();
                foreach (Rune r in e.Text.EnumerateRunes())
                {
                    runes.Add(r.Value);
                }

                foreach (int cp in runes)
                {
                    int share = runes.Count == 1 ? adv : adv / runes.Count;
                    if (runes.Count > 1 && table.ContainsKey(cp))
                    {
                        continue;
                    }

                    if (!table.TryGetValue(cp, out Dictionary<int, int>? counts))
                    {
                        table[cp] = counts = [];
                    }

                    counts[share] = counts.GetValueOrDefault(share) + (runes.Count == 1 ? 1 : 0);
                }
            }
        }

        // Each font's table: the most frequent advance of every character; the space comes from the glyphs the page showed for it.
        foreach ((int font, Dictionary<int, Dictionary<int, int>> table) in _charAdvances)
        {
            var resolved = new Dictionary<int, int>();
            foreach ((int cp, Dictionary<int, int> counts) in table)
            {
                int best = 0;
                int bestCount = -1;
                foreach ((int adv, int n) in counts)
                {
                    if (n > bestCount || (n == bestCount && adv < best))
                    {
                        best = adv;
                        bestCount = n;
                    }
                }

                resolved[cp] = best;
            }

            if (!resolved.ContainsKey(' '))
            {
                resolved[' '] = SpaceAdvance(font);
            }

            _ghostAdvance[font] = resolved;
        }
    }

    private int SpaceAdvance(int font)
    {
        var counts = new Dictionary<int, int>();
        foreach (CapturedGlyph g in _cap.Glyphs)
        {
            if (g.Font == font && g.Unicode == " ")
            {
                int a = AdvanceOf(g);
                counts[a] = counts.GetValueOrDefault(a) + 1;
            }
        }

        int best = 250;
        int bestCount = 0;
        foreach ((int a, int n) in counts)
        {
            if (n > bestCount || (n == bestCount && a < best))
            {
                best = a;
                bestCount = n;
            }
        }

        return best;
    }

    private static int AdvanceOf(CapturedGlyph g) => g.Shape?.Advance ?? (int)Math.Clamp(Math.Round(g.Width * 1000.0), 0, 65535);

    private Dictionary<int, Dictionary<int, int>> FontTable(int font)
    {
        if (!_charAdvances.TryGetValue(font, out Dictionary<int, Dictionary<int, int>>? t))
        {
            _charAdvances[font] = t = [];
        }

        return t;
    }

    private double GhostAdvance(string text, int font)
    {
        Dictionary<int, int> table = _ghostAdvance[font];
        double sum = 0;
        foreach (Rune r in text.EnumerateRunes())
        {
            sum += table.TryGetValue(r.Value, out int a) ? a : 500;
        }

        return sum;
    }

    // ---------------------------------------------------------------- writing a line

    private sealed class ChainBuilder
    {
        private readonly FixedTextPage _owner;
        private readonly Dictionary<SpanStyle, int> _keys = [];

        internal ChainBuilder(FixedTextPage owner) => _owner = owner;

        internal LineFrame? Frame { get; private set; }

        internal List<PackEntry> Entries { get; } = [];

        internal List<SpanStyle> Styles { get; } = [];

        /// <summary>Direction of each unit in the chain, by unit id.</summary>
        internal Dictionary<int, bool> UnitRtl { get; } = [];

        /// <summary>The highest z-index of the runs in the chain.</summary>
        internal int Z { get; set; }

        /// <summary>Whether every glyph of the chain is mapped privately (nothing to select or read).</summary>
        internal bool OnlyPrivate { get; set; } = true;

        internal void Start(PdfMatrix m) => Frame = LineFrame.Create(m, _owner._ctx.PxPerPt);

        /// <summary>Whether glyphs far from the first one's baseline may join the chain: true only for vertical text, whose glyphs stack along it.</summary>
        internal bool AllowDrop { get; set; }

        internal bool TryAdd(PdfMatrix m, out double u, out double v, out double size)
        {
            u = v = size = 0;
            if (Frame is null)
            {
                Frame = LineFrame.Create(m, _owner._ctx.PxPerPt);
                if (Frame is null)
                {
                    return false;
                }
            }

            // A glyph on another line starts a frame of its own: placing a whole page in one line would rest every later line on the browser's
            // idea of how wide the lines before it were.
            if (!Frame.Value.TryPlace(m, out u, out v, out size))
            {
                return false;
            }

            return AllowDrop || Math.Abs(v) <= 0.6 * size;
        }

        internal int StyleKey(SpanStyle s)
        {
            if (!_keys.TryGetValue(s, out int k))
            {
                k = Styles.Count;
                Styles.Add(s);
                _keys[s] = k;
            }

            return k;
        }

        internal void Reset()
        {
            Frame = null;
            Entries.Clear();
            UnitRtl.Clear();
            Styles.Clear();
            _keys.Clear();
            Z = 0;
            OnlyPrivate = true;
        }
    }

    private void EmitPiece(Piece piece, MutableNode parent, bool stacked)
    {
        var chain = new ChainBuilder(this) { AllowDrop = piece.Vertical };
        bool rtl = piece.Rtl;
        double lastSize = 0;
        double lastV = 0;
        string? lastColor = null;
        Variant? lastVariant = null;
        bool lastGhost = true;
        int lastAnchor = 0;
        foreach (Ent e in piece.Ents)
        {
            if (e.Synthetic)
            {
                if (chain.Entries.Count == 0)
                {
                    continue;
                }

                string family;
                double units;
                if (_css && !e.Ghost)
                {
                    family = CssClass(e.Font);
                    units = GhostAdvance(" ", e.Font);
                }
                else if (e.Ghost || lastGhost)
                {
                    family = GhostFamily(e.Font);
                    _ghostFonts.Add(e.Font);
                    units = GhostAdvance(" ", e.Font);
                }
                else
                {
                    Variant sv = ForSpace(lastVariant, e.Font, rtl);
                    family = sv.Family;
                    units = SpaceShape(e.Font).Advance;
                }

                int sk = chain.StyleKey(new SpanStyle(family, lastSize, lastColor, lastV, lastAnchor));
                chain.Entries.Add(new PackEntry { Adv = units / 1000.0 * lastSize, Size = lastSize, Key = sk, Text = " " });
                continue;
            }

            CapturedGlyph g = e.Glyph!;
            if (!chain.TryAdd(g.Matrix, out double u, out double v, out double size))
            {
                FlushChain(parent, chain, rtl, stacked);
                chain.Start(g.Matrix);
                if (!chain.TryAdd(g.Matrix, out u, out v, out size))
                {
                    continue;
                }
            }

            CapturedRun run = _cap.Runs[g.Run];
            string fam;
            string text;
            double adv;
            string? color;
            Variant? variant = null;
            int anchor = 0;
            bool notText = false;
            if (_css && !e.Ghost)
            {
                if (e.Text is null)
                {
                    continue;
                }

                // No font is written: the reader's own font sets the word, so each word is placed on its own.
                fam = CssClass(e.Font);
                text = e.Text;
                adv = GhostAdvance(text, e.Font);
                color = run.FillCss;
                anchor = e.Word;
                chain.OnlyPrivate = false;
            }
            else if (e.Ghost)
            {
                fam = GhostFamily(e.Font);
                _ghostFonts.Add(e.Font);
                text = e.Text ?? string.Empty;
                adv = GhostAdvance(text, e.Font);
                color = "transparent";
                chain.OnlyPrivate = false;
            }
            else
            {
                GlyphShape shape = g.Shape!;
                int[]? cps = Characters(e.Text);
                if (cps is null)
                {
                    variant = ForPrivate(e.Font, shape);
                    text = char.ConvertFromUtf32(shape.Character);
                    notText = e.Orphan;
                }
                else if (cps.Length == 1)
                {
                    variant = ForSingle(e.Font, rtl, cps[0], shape);
                    text = e.Text!;
                    chain.OnlyPrivate = false;
                }
                else
                {
                    variant = ForSequence(e.Font, rtl, cps, shape);
                    text = e.Text!;
                    chain.OnlyPrivate = false;
                }

                fam = variant.Family;
                adv = shape.Advance;
                color = run.FillCss;
            }

            chain.Z = Math.Max(chain.Z, run.Z);
            lastSize = Math.Round(size, 3);
            lastV = Math.Round(v, 3);
            lastColor = color;
            lastVariant = variant;
            lastGhost = e.Ghost;
            lastAnchor = anchor;
            int key = chain.StyleKey(new SpanStyle(fam, lastSize, color, lastV, anchor, notText));
            chain.Entries.Add(new PackEntry { Pos = u, HasPos = true, Adv = adv / 1000.0 * size, Size = size, Key = key, Text = text, UnitId = e.UnitId });
            if (e.UnitId != 0)
            {
                chain.UnitRtl[e.UnitId] = e.UnitRtl;
            }
        }

        FlushChain(parent, chain, rtl, stacked);
    }

    private void FlushChain(MutableNode parent, ChainBuilder chain, bool rtl, bool stacked)
    {
        if (chain.Entries.Count == 0 || chain.Frame is not { } frame)
        {
            chain.Reset();
            return;
        }

        double shift = 0;
        List<PackEntry> entries = chain.Entries;
        SpanStyle first = chain.Styles[entries[0].Key];
        double right = double.MinValue;
        foreach (PackEntry e in entries)
        {
            if (e.HasPos)
            {
                right = Math.Max(right, e.Pos + e.Adv);
            }
        }

        // Right-to-left text starts at the right edge of the line and each glyph is placed by its distance from there.
        if (rtl)
        {
            shift = right;
        }

        // Glyphs of a word that runs the other way become one unit: it is placed like a single glyph and lays its own glyphs out in its own direction.
        var outer = new List<PackEntry>();
        var units = new Dictionary<int, List<PackEntry>>();
        var unitSpan = new Dictionary<int, (double Left, double Right)>();
        foreach (PackEntry e in entries)
        {
            if (e.UnitId == 0 || !e.HasPos)
            {
                if (e.UnitId == 0)
                {
                    PackEntry plain = e;
                    if (rtl && plain.HasPos)
                    {
                        plain.Pos = right - (plain.Pos + plain.Adv);
                    }

                    outer.Add(plain);
                }

                continue;
            }

            if (!units.TryGetValue(e.UnitId, out List<PackEntry>? inner))
            {
                units[e.UnitId] = inner = [];
                unitSpan[e.UnitId] = (e.Pos, e.Pos + e.Adv);
                outer.Add(new PackEntry { HasPos = true, Key = -e.UnitId, UnitId = e.UnitId, Size = e.Size, Text = string.Empty });
            }

            inner.Add(e);
            (double l, double r) = unitSpan[e.UnitId];
            unitSpan[e.UnitId] = (Math.Min(l, e.Pos), Math.Max(r, e.Pos + e.Adv));
        }

        for (int i = 0; i < outer.Count; i++)
        {
            PackEntry e = outer[i];
            if (e.UnitId != 0)
            {
                (double l, double r) = unitSpan[e.UnitId];
                e.Pos = rtl ? right - r : l;
                e.Adv = r - l;
                outer[i] = e;
            }
        }

        HtmlBuilder b = _ctx.Builder;
        List<PackedSpan> spans = SpanPacker.Pack(outer);
        string cls = "t " + first.Family + (rtl ? " r" : string.Empty);
        string boxStyle = BoxCss(frame.Transform(shift), first, stacked ? chain.Z : 0);
        MutableNode div = chain.OnlyPrivate
            ? b.Add(parent, "div", ("class", cls), ("aria-hidden", "true"), ("style", boxStyle))
            : b.Add(parent, "div", ("class", cls), ("style", boxStyle));
        foreach (PackedSpan s in spans)
        {
            if (s.UnitId != 0)
            {
                bool unitRtl = chain.UnitRtl[s.UnitId];
                (double l, double r) = unitSpan[s.UnitId];
                var innerEntries = new List<PackEntry>();
                foreach (PackEntry e in units[s.UnitId])
                {
                    PackEntry inner = e;
                    inner.Pos = unitRtl ? r - (e.Pos + e.Adv) : e.Pos - l;
                    inner.UnitId = 0;
                    innerEntries.Add(inner);
                }

                MutableNode unit = b.Add(div, "span", ("class", unitRtl ? "u r" : "u"));
                if (Math.Abs(s.Margin) >= 0.0005)
                {
                    unit.SetAttribute("style", (rtl ? "margin-right:" : "margin-left:") + CssFormat.Px(s.Margin));
                }

                foreach (PackedSpan inner in SpanPacker.Pack(innerEntries))
                {
                    WriteSpan(unit, chain, first, inner, unitRtl);
                }

                continue;
            }

            WriteSpan(div, chain, first, s, rtl);
        }

        chain.Reset();
    }

    private void WriteSpan(MutableNode parent, ChainBuilder chain, SpanStyle first, PackedSpan s, bool rtl)
    {
        HtmlBuilder b = _ctx.Builder;
        SpanStyle st = chain.Styles[s.Key];
        MutableNode span = b.Add(parent, "span");
        if (st.Family != first.Family)
        {
            span.SetAttribute("class", st.Family);
        }

        bool glyphsOnly = _privateFamilies.Contains(st.Family);
        bool notText = st.NotText;
        if (glyphsOnly)
        {
            span.SetAttribute("aria-hidden", "true");
        }

        string css = SpanCss(st, first, s, rtl);
        if (css.Length > 0)
        {
            span.SetAttribute("style", css);
        }

        // The characters that only stand for glyphs the PDF gave no Unicode value, where the page's text layer has no word for the glyph
        // (recognised text stands in for the layer, an annotation's appearance, a glyph drawn twice), are drawn from generated content:
        // they are in the picture but are not text, so a reader neither selects nor copies them. A glyph of the layer keeps its
        // character as the placeholder of an unmapped glyph, as the layer's own text has one.
        if (notText)
        {
            span.SetAttribute("data-g", s.Text.ToString());
        }
        else
        {
            b.AddText(span, s.Text.ToString());
        }
    }

    private static string SpanCss(SpanStyle st, SpanStyle chain, PackedSpan s, bool rtl)
    {
        var sb = new StringBuilder();
        void Add(string name, string value)
        {
            if (sb.Length > 0)
            {
                sb.Append(';');
            }

            sb.Append(name).Append(':').Append(value);
        }

        // Every span sets its size: the box itself stays at size 0 (see BoxCss).
        Add("font-size", CssFormat.Px(st.Size));

        if (st.Color != chain.Color && st.Color is not null)
        {
            Add("color", st.Color);
        }

        if (Math.Abs(s.Margin) >= 0.0005)
        {
            Add(rtl ? "margin-right" : "margin-left", CssFormat.Px(s.Margin));
        }

        if (Math.Abs(s.Letter) >= 0.0005)
        {
            Add("letter-spacing", CssFormat.Px(s.Letter));
        }

        if (Math.Abs(st.V) >= 0.01)
        {
            Add("position", "relative");
            Add("top", CssFormat.Px(st.V));
        }

        return sb.ToString();
    }

    /// <summary>
    /// The style of a line's box: the transform that puts it on the page, the colour of its first span and, when the composer stacks by z-index, the line's place in
    /// the painting order. The box keeps font size 0 on purpose. A browser rounds a font's ascent and descent to whole pixels and, when the descent rounds down,
    /// moves one pixel from the ascent to it; a line whose strut had a size would then sit that pixel higher or lower depending on the size. With a zero strut
    /// every span's zero-height box sits at or below the baseline and the baseline stays at the top of the box.
    /// </summary>
    private static string BoxCss(string transform, SpanStyle st, int z)
    {
        string css = "transform:" + transform;
        if (st.Color is not null)
        {
            css += ";color:" + st.Color;
        }

        return z > 0 ? css + ";z-index:" + z.ToString(CultureInfo.InvariantCulture) : css;
    }

    /// <summary>The page's words as transparent boxes, for text that was recognised rather than read from the file (there are no glyphs to follow).</summary>
    private void WordOverlay(MutableNode container)
    {
        HtmlBuilder b = _ctx.Builder;
        double f = _ctx.PxPerPt;
        double pageTop = _ctx.PageHeightPt;
        foreach (PdfHtmlTextBlock block in _ctx.Analysis.Text.Blocks)
        {
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                if (line.Words.Count == 0)
                {
                    continue;
                }

                MutableNode p = b.Add(container, "div", ("class", "ol"));
                if (line.Direction == PdfTextDirection.RightToLeft)
                {
                    p.SetAttribute("dir", "rtl");
                }

                bool first = true;
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    if (w.Text.Length == 0)
                    {
                        continue;
                    }

                    if (!first)
                    {
                        b.AddText(p, " ");
                    }

                    first = false;
                    PdfRectangle r = w.Bounds;
                    double height = Math.Max(r.Height, w.FontSize) * f;
                    string style = "left:" + CssFormat.Px(r.Left * f) + ";top:" + CssFormat.Px((pageTop - r.Top) * f) + ";font-size:" + CssFormat.Px(w.FontSize * f) + ";line-height:" + CssFormat.Px(height);
                    b.AddText(b.Add(p, "span", ("class", "ow"), ("style", style)), w.Text);
                }
            }
        }
    }
}
