using System.Globalization;
using System.Text;
using OneFont;
using OnePdf.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// The text renderer's state for one page. Visible text is drawn in painting order as private-use characters of a font made of the glyphs the
/// page shows (generated content, so it is never selected or copied); the text a reader selects and copies is laid over the page, last, in reading
/// order, as transparent text in a font with the same advances. Painting order and reading order can differ as much as they like, because each is
/// its own layer.
/// </summary>
internal sealed class FixedTextPage
{
    private readonly record struct SpanStyle(string Family, double Size, string? Color, double V);

    private sealed class Entry
    {
        internal CapturedGlyph? Glyph;
        internal string Text = string.Empty;
        internal int Font;
    }

    private readonly FixedTextContext _ctx;
    private readonly TextCapture _cap;
    private readonly Dictionary<RunKey, Queue<int>> _byKey = [];
    private readonly List<List<int>> _groups = [];
    private readonly List<MutableNode?> _shells = [];
    private readonly string _prefix;
    private readonly SortedDictionary<int, SortedSet<int>> _usedShapes = [];
    private readonly Dictionary<int, Dictionary<int, Dictionary<int, int>>> _charAdvances = [];
    private readonly Dictionary<int, Dictionary<int, int>> _ghostAdvance = [];
    private Dictionary<(long, long), List<int>>? _grid;
    private HashSet<int>? _taken;
    private bool _finished;

    internal FixedTextPage(FixedTextContext ctx)
    {
        _ctx = ctx;
        _prefix = "p" + (ctx.Analysis.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        _cap = TextCapture.Run(ctx.Analysis.DisplayList);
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

        BuildGroups();
    }

    private void BuildGroups()
    {
        int cur = -1;
        CapturedRun? last = null;
        foreach (CapturedRun r in _cap.Runs)
        {
            if (!r.Decor || r.GlyphCount == 0)
            {
                cur = -1;
                last = null;
                continue;
            }

            bool join = cur >= 0 && last is not null && !r.IsVertical && !last.IsVertical && last.Barrier == r.Barrier && last.Annotation == r.Annotation
                && string.Equals(last.Compositing, r.Compositing, StringComparison.Ordinal);
            if (!join)
            {
                _groups.Add([]);
                _shells.Add(null);
                cur = _groups.Count - 1;
            }

            _groups[cur].Add(r.Index);
            r.Group = cur;
            last = r;
        }
    }

    internal FixedTextResult Render(in PdfGlyphRun run, in PdfGraphicsState state, string? fillCss, bool visible)
    {
        if (!_byKey.TryGetValue(RunKey.From(run, state), out Queue<int>? q) || q.Count == 0)
        {
            return new FixedTextResult(null, false);
        }

        CapturedRun cr = _cap.Runs[q.Dequeue()];
        cr.Called = true;
        cr.FillCss = fillCss;
        cr.Visible = visible && fillCss is not null;
        if (!cr.Decor || !cr.Visible)
        {
            return new FixedTextResult(null, false);
        }

        if (_shells[cr.Group] is null)
        {
            MutableNode shell = _ctx.Builder.Element("div", ("class", "g"));
            _shells[cr.Group] = shell;
            return new FixedTextResult(shell, true);
        }

        return new FixedTextResult(null, true);
    }

    internal MutableNode? Finish()
    {
        if (_finished)
        {
            return null;
        }

        _finished = true;
        HtmlBuilder b = _ctx.Builder;
        MutableNode container = b.Element("div", ("class", "ov"));
        MutableNode style = b.Add(container, "style");
        for (int g = 0; g < _groups.Count; g++)
        {
            if (_shells[g] is { } shell)
            {
                BuildDecor(_groups[g], shell);
            }
        }

        BuildOverlay(container);

        var css = new StringBuilder();
        foreach ((int font, SortedSet<int> shapes) in _usedShapes)
        {
            string family = _prefix + "d" + font.ToString(CultureInfo.InvariantCulture);
            AddFace(css, family, BuildDecorFont(_cap.Fonts[font], shapes));
        }

        foreach ((int font, Dictionary<int, int> table) in _ghostAdvance)
        {
            string family = _prefix + "g" + font.ToString(CultureInfo.InvariantCulture);
            AddFace(css, family, BuildGhostFont(table));
        }

        b.AddText(style, css.ToString());
        return container;
    }

    private void AddFace(StringBuilder css, string family, byte[]? woff2)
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
            .Append(family).Append('{').Append("font-family:").Append(family).Append('}');
    }

    // ---------------------------------------------------------------- visible text

    private void BuildDecor(List<int> runs, MutableNode shell)
    {
        var chain = new ChainBuilder(this);
        foreach (int ri in runs)
        {
            CapturedRun cr = _cap.Runs[ri];
            if (!cr.Called || !cr.Visible || cr.FillCss is null)
            {
                continue;
            }

            for (int i = 0; i < cr.GlyphCount; i++)
            {
                CapturedGlyph g = _cap.Glyphs[cr.FirstGlyph + i];
                if (g.Shape is not { } shape)
                {
                    continue;
                }

                // Spaces are glyphs of the font too, so a line stays one span instead of one per word.
                if (shape.Blank && chain.Entries.Count == 0)
                {
                    continue;
                }

                if (!chain.TryAdd(g.Matrix, out double u, out double v, out double size))
                {
                    FlushDecor(chain, shell);
                    chain.Start(g.Matrix);
                    if (shape.Blank || !chain.TryAdd(g.Matrix, out u, out v, out size))
                    {
                        continue;
                    }
                }

                string family = _prefix + "d" + g.Font.ToString(CultureInfo.InvariantCulture);
                int key = chain.StyleKey(new SpanStyle(family, Math.Round(size, 3), cr.FillCss, Math.Round(v, 3)));
                chain.Entries.Add(new PackEntry
                {
                    Pos = u,
                    HasPos = true,
                    Adv = shape.Advance / 1000.0 * size,
                    Size = size,
                    Key = key,
                    Text = char.ConvertFromUtf32(shape.Character),
                });
                if (!_usedShapes.TryGetValue(g.Font, out SortedSet<int>? set))
                {
                    _usedShapes[g.Font] = set = [];
                }

                set.Add(shape.Id);
                if (cr.IsVertical)
                {
                    FlushDecor(chain, shell);
                }
            }
        }

        FlushDecor(chain, shell);
    }

    private void FlushDecor(ChainBuilder chain, MutableNode parent)
    {
        if (chain.Entries.Count > 0 && chain.Frame is { } frame)
        {
            HtmlBuilder b = _ctx.Builder;
            List<PackedSpan> spans = SpanPacker.Pack(chain.Entries);
            SpanStyle first = chain.Styles[spans[0].Key];
            MutableNode div = b.Add(parent, "div", ("class", "t d " + first.Family), ("aria-hidden", "true"), ("style", BoxCss(frame.Transform(0), first)));
            foreach (PackedSpan s in spans)
            {
                SpanStyle st = chain.Styles[s.Key];
                MutableNode span = b.Add(div, "span", ("class", st.Family == first.Family ? "n" : "n " + st.Family), ("data-g", s.Text.ToString()));
                string css = SpanCss(st, first, s, false);
                if (css.Length > 0)
                {
                    span.SetAttribute("style", css);
                }
            }
        }

        chain.Reset();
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
    /// The style the chain's box carries for its spans: the first span's font family (by class) and colour. The box keeps font size 0 on purpose. A browser rounds
    /// a font's ascent and descent to whole pixels and, when the descent rounds down, moves one pixel from the ascent to it; a line whose strut had a size would
    /// then sit that pixel higher or lower depending on the size. With a zero strut every span's zero-height box sits at or below the baseline and the baseline stays at the top of the box.
    /// </summary>
    private static string BoxCss(string transform, SpanStyle st)
    {
        string css = "transform:" + transform;
        return st.Color is null ? css : css + ";color:" + st.Color;
    }

    private sealed class ChainBuilder
    {
        private readonly FixedTextPage _owner;
        private readonly Dictionary<SpanStyle, int> _keys = [];

        internal ChainBuilder(FixedTextPage owner) => _owner = owner;

        internal LineFrame? Frame { get; private set; }

        internal List<PackEntry> Entries { get; } = [];

        internal List<SpanStyle> Styles { get; } = [];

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
            Styles.Clear();
            _keys.Clear();
        }
    }

    // ---------------------------------------------------------------- selectable text

    private void BuildOverlay(MutableNode container)
    {
        PdfPageText layer = _ctx.Analysis.TextLayer;
        bool recognised = _ctx.Analysis.Text.Origin == PdfHtmlTextOrigin.Recognized;
        List<(List<Entry> Entries, bool Rtl, bool Vertical)>? lines = recognised ? null : CollectLines(layer);
        if (lines is null)
        {
            WordOverlay(container);
            return;
        }

        CountAdvances(lines);
        foreach ((List<Entry> entries, bool rtl, bool vertical) in lines)
        {
            EmitLine(container, entries, rtl, vertical);
        }
    }

    private List<(List<Entry>, bool, bool)>? CollectLines(PdfPageText layer)
    {
        IReadOnlyList<PdfTextGlyph> glyphs = layer.Glyphs;
        var lines = new List<(List<Entry>, bool, bool)>();
        int matched = 0;
        int missing = 0;
        IndexGlyphs();
        foreach (PdfTextBlock block in layer.Blocks)
        {
            foreach (PdfTextLine line in block.Lines)
            {
                bool rtl = line.Direction == PdfTextDirection.RightToLeft && !line.IsVertical;
                var entries = new List<Entry>();
                Entry? previous = null;
                foreach (PdfTextWord word in line.Words)
                {
                    var wordEntries = WordEntries(word, glyphs, rtl, ref matched, ref missing);
                    if (wordEntries.Count == 0)
                    {
                        continue;
                    }

                    if (previous is not null)
                    {
                        entries.Add(new Entry { Text = " ", Font = previous.Font });
                    }

                    entries.AddRange(wordEntries);
                    previous = wordEntries[^1];
                }

                if (entries.Count > 0)
                {
                    lines.Add((entries, rtl, line.IsVertical));
                }
            }
        }

        // The glyph numbering of the extraction must agree with the replay; if it does not, the words' own boxes are the fallback.
        if (matched == 0 || missing * 20 > matched + missing)
        {
            if (matched + missing > 0)
            {
                _ctx.Emit.Report(PdfSeverity.Info, "text-unmatched", "the page's glyphs could not be matched to its drawing; its text is placed word by word");
            }

            return null;
        }

        return lines;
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

    private List<Entry> WordEntries(PdfTextWord word, IReadOnlyList<PdfTextGlyph> glyphs, bool lineRtl, ref int matched, ref int missing)
    {
        var visual = new List<Entry>();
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
            if (text.Length == 0)
            {
                continue;
            }

            visual.Add(new Entry { Glyph = cg, Text = text, Font = cg.Font });
        }

        // DOM order is the word's logical order: the glyphs run in visual order, so a right-to-left word is turned round when that is what
        // makes the glyph texts spell the word.
        string forward = string.Concat(visual.Select(static e => e.Text));
        if (forward != word.Text)
        {
            var reversed = new List<Entry>(visual);
            reversed.Reverse();
            string backward = string.Concat(reversed.Select(static e => e.Text));
            if (backward == word.Text || (lineRtl && forward != word.Text))
            {
                return reversed;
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

    private void CountAdvances(List<(List<Entry> Entries, bool Rtl, bool Vertical)> lines)
    {
        foreach ((List<Entry> entries, _, _) in lines)
        {
            foreach (Entry e in entries)
            {
                if (e.Glyph is null)
                {
                    continue;
                }

                Dictionary<int, Dictionary<int, int>> table = FontTable(e.Font);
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

    private double TextAdvance(string text, int font, double size)
    {
        Dictionary<int, int> table = _ghostAdvance[font];
        double sum = 0;
        foreach (Rune r in text.EnumerateRunes())
        {
            sum += table.TryGetValue(r.Value, out int a) ? a : 500;
        }

        return sum / 1000.0 * size;
    }

    private void EmitLine(MutableNode container, List<Entry> entries, bool rtl, bool vertical)
    {
        var chain = new ChainBuilder(this) { AllowDrop = vertical };
        var spanEntries = new List<(Entry E, int Index)>();
        double lastSize = 0;
        int lastKey = 0;
        foreach (Entry e in entries)
        {
            if (e.Glyph is null)
            {
                if (chain.Entries.Count > 0)
                {
                    chain.Entries.Add(new PackEntry { Adv = TextAdvance(e.Text, e.Font, lastSize), Size = lastSize, Key = lastKey, Text = e.Text });
                }

                continue;
            }

            if (!chain.TryAdd(e.Glyph.Matrix, out double u, out double v, out double size))
            {
                FlushOverlay(container, chain, rtl);
                chain.Start(e.Glyph.Matrix);
                if (!chain.TryAdd(e.Glyph.Matrix, out u, out v, out size))
                {
                    continue;
                }
            }

            string family = _prefix + "g" + e.Font.ToString(CultureInfo.InvariantCulture);
            lastSize = Math.Round(size, 3);
            lastKey = chain.StyleKey(new SpanStyle(family, lastSize, null, Math.Round(v, 3)));
            chain.Entries.Add(new PackEntry { Pos = u, HasPos = true, Adv = TextAdvance(e.Text, e.Font, size), Size = size, Key = lastKey, Text = e.Text });
        }

        _ = spanEntries;
        FlushOverlay(container, chain, rtl);
    }

    private void FlushOverlay(MutableNode container, ChainBuilder chain, bool rtl)
    {
        if (chain.Entries.Count == 0 || chain.Frame is not { } frame)
        {
            chain.Reset();
            return;
        }

        double shift = 0;
        List<PackEntry> entries = chain.Entries;
        if (rtl)
        {
            // Right-to-left text starts at the right edge of the line and each glyph is placed by its distance from there.
            double right = double.MinValue;
            foreach (PackEntry e in entries)
            {
                if (e.HasPos)
                {
                    right = Math.Max(right, e.Pos + e.Adv);
                }
            }

            shift = right;
            for (int i = 0; i < entries.Count; i++)
            {
                PackEntry e = entries[i];
                if (e.HasPos)
                {
                    e.Pos = right - (e.Pos + e.Adv);
                    entries[i] = e;
                }
            }
        }

        HtmlBuilder b = _ctx.Builder;
        List<PackedSpan> spans = SpanPacker.Pack(entries);
        SpanStyle first = chain.Styles[spans[0].Key];
        MutableNode div = b.Add(container, "div", ("class", (rtl ? "t o r " : "t o ") + first.Family), ("style", BoxCss(frame.Transform(shift), first)));
        foreach (PackedSpan s in spans)
        {
            SpanStyle st = chain.Styles[s.Key];
            MutableNode span = b.Add(div, "span");
            if (st.Family != first.Family)
            {
                span.SetAttribute("class", st.Family);
            }

            string css = SpanCss(st, first, s, rtl);
            if (css.Length > 0)
            {
                span.SetAttribute("style", css);
            }

            b.AddText(span, s.Text.ToString());
        }

        chain.Reset();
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

    // ---------------------------------------------------------------- fonts

    private static byte[]? BuildDecorFont(PageFont font, SortedSet<int> shapeIds)
    {
        var fb = new FontBuilder(1000) { FamilyName = "Page", Ascent = 500, Descent = -500 };
        foreach (int id in shapeIds)
        {
            GlyphShape s = font.Shapes[id];
            int gid = fb.AddGlyph(s.Outline, s.Advance);
            fb.Map(s.Character, gid);
        }

        return WebFont.ToWoff2(fb.Build());
    }

    private static byte[]? BuildGhostFont(Dictionary<int, int> table)
    {
        var fb = new FontBuilder(1000) { FamilyName = "Text", Ascent = 500, Descent = -500 };
        var glyphByAdvance = new SortedDictionary<int, int>();
        foreach (int adv in table.Values.Distinct().Order())
        {
            glyphByAdvance[adv] = fb.AddGlyph(null, adv);
        }

        foreach ((int cp, int adv) in table.OrderBy(static kv => kv.Key))
        {
            fb.Map(cp, glyphByAdvance[adv]);
        }

        return WebFont.ToWoff2(fb.Build());
    }
}
