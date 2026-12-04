using System.Globalization;
using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>What the page's builders share: the text statistics, the converter's link policy for this page and the run styles that follow from the options.</summary>
internal sealed class SemanticPageContext
{
    private readonly string?[] _hrefs;
    private readonly bool[] _resolved;
    private int _lineSeq;
    private int _noteSeq;

    internal SemanticPageContext(EmitContext context, TextStats stats)
    {
        Context = context;
        Stats = stats;
        _hrefs = new string?[context.Analysis.Links.Count];
        _resolved = new bool[_hrefs.Length];
        LinkUsed = new bool[_hrefs.Length];
    }

    internal EmitContext Context { get; }

    /// <summary>The page's web font faces when fonts are written, else null.</summary>
    internal SemanticFaces? Faces { get; set; }

    internal TextStats Stats { get; }

    internal PdfHtmlPageAnalysis Analysis => Context.Analysis;

    internal bool[] LinkUsed { get; }

    /// <summary>True while two builders fill one page: the unplaced links are reported once, by <see cref="ReportUnplacedLinks"/>, after both.</summary>
    internal bool DeferLinkReport { get; set; }

    internal void ReportUnplacedLinks()
    {
        if (DeferLinkReport)
        {
            return;
        }

        for (int i = 0; i < LinkUsed.Length; i++)
        {
            if (!LinkUsed[i])
            {
                Context.Report(PdfSeverity.Info, "link-unplaced", "a link that covers no text was left out of the reflowing output");
            }
        }
    }

    internal int NextLine() => ++_lineSeq;

    private bool _rasterTried;
    private double _rasterDpi;
    private OneImage.Image? _raster;

    /// <summary>
    /// Writes the page picture of <paramref name="area"/> (upright page space) as an image node, drawing the page once for all the areas cut from it. Null when
    /// the area is too small or most of the page, or the page cannot be drawn (reported).
    /// </summary>
    internal SNode? CutRegion(PdfRectangle area, string? alt)
    {
        PdfHtmlPageAnalysis a = Analysis;
        double w = area.Right - area.Left;
        double h = area.Top - area.Bottom;
        if (w < 24 || h < 24 || w * h > a.Width * a.Height * 0.85)
        {
            return null;
        }

        try
        {
            if (!_rasterTried)
            {
                _rasterTried = true;
                _rasterDpi = PageRasterizer.FitDpi(Context.Options.RasterDpi, a.Width, a.Height, Context.Options.MaxRasterPixels);
                _raster = Context.Document.RenderPage(a.PageIndex, _rasterDpi, Context.CancellationToken);
            }
        }
        catch (OneImage.ImageException ex)
        {
            Context.Report(PdfSeverity.Error, "raster-failed", "the page picture could not be drawn: " + ex.Message);
        }

        return _raster is null ? null : SemanticImages.RegionImage(Context, _raster, _rasterDpi, area, a.Height, alt);
    }

    internal string NextNoteId(out string refId)
    {
        int n = ++_noteSeq;
        string page = RunBuilder.Num(Analysis.PageIndex + 1);
        refId = "fnref-" + page + "-" + RunBuilder.Num(n);
        return "fn-" + page + "-" + RunBuilder.Num(n);
    }

    /// <summary>The kept link target for the word, or null. Marks the link as placed.</summary>
    internal string? HrefFor(PdfRectangle word)
    {
        int link = SemanticEmitter.FindLink(Analysis.Links, word);
        if (link < 0)
        {
            return null;
        }

        if (!_resolved[link])
        {
            _hrefs[link] = Context.ResolveHref(Analysis.Links[link]);
            _resolved[link] = true;
        }

        if (_hrefs[link] is not null)
        {
            LinkUsed[link] = true;
        }

        return _hrefs[link];
    }

    /// <summary>The style of a word of a line: weight and slant from its font, super- or subscript from where it stands against the line, and a family mark when the font differs from the document's.</summary>
    internal RunStyle StyleOf(PdfHtmlTextWord w, PdfHtmlTextLine line, double lineSize, string? lang = null)
    {
        RunKind kind = RunKind.Normal;
        string? family = null;
        if (lineSize > 0 && w.FontSize < lineSize * 0.82 && line.Words.Count > 1 || w.NoSpaceBefore && lineSize > 0 && w.FontSize < lineSize * 0.82)
        {
            double mid = (w.Bounds.Bottom + w.Bounds.Top) / 2;
            double lineMid = (line.Bounds.Bottom + line.Bounds.Top) / 2;
            if (mid > lineMid + lineSize * 0.1)
            {
                kind = RunKind.Superscript;
            }
            else if (mid < lineMid - lineSize * 0.1)
            {
                kind = RunKind.Subscript;
            }
        }

        if (Context.Options.FontMapping == PdfHtmlFontMapping.Generic && w.FontName is not null)
        {
            string f = FontStyle.Family(w.FontName);
            if (f != Stats.Family)
            {
                if (f == "mono")
                {
                    kind = kind == RunKind.Normal ? RunKind.Code : kind;
                }
                else
                {
                    family = f;
                }
            }
        }

        string? face = Faces?.ClassFor(w.FontName);
        return new RunStyle(w.IsBold, w.IsItalic, kind, HrefFor(w.Bounds), lang, face is null ? family : null, face);
    }
}

/// <summary>
/// Builds the page model of a page that has no usable structure tree: headings from size, weight and the outline, paragraphs from the lines OnePDF grouped,
/// lists from their markers and indents, figures from the images the page draws, notes from small print, and the form fields and comments the page carries.
/// Tables are written in <see cref="AddTableBlock"/>, which is the one place a table detector plugs in.
/// </summary>
internal sealed partial class UntaggedBuilder
{
    private const string TerminalPunctuation = ".!?:;\u2026\u3002\uFF01\uFF1F\uFF1A\uFF1B\u0964\u06D4\u061F\"\u201D\u2019\u00BB)]}";

    private readonly SemanticPageContext _p;
    private readonly PageObjects _objects;
    private readonly List<OutlineEntry> _outline;
    private readonly HashSet<string> _outlineTitles = new(StringComparer.Ordinal);
    private readonly List<Flow> _flow = [];
    private readonly SPage _page = new();
    private readonly List<(SNode Note, string Marker, string Id, string RefId)> _notes = [];

    private readonly IReadOnlyList<PdfHtmlTextBlock> _blocks;
    private readonly IReadOnlyList<int>? _orders;
    private readonly bool _textOnly;
    private int _currentOrder = -1;

    internal UntaggedBuilder(SemanticPageContext context, PageObjects objects)
        : this(context, objects, context.Analysis.Text.Blocks, null)
    {
    }

    /// <summary>
    /// Builds only the text <paramref name="blocks"/> (the part of a tagged page its tree leaves out), each carrying the index it has in the page's reading
    /// order in <paramref name="orders"/>. Pictures, form fields and comments are the tagged builder's.
    /// </summary>
    internal UntaggedBuilder(SemanticPageContext context, PageObjects objects, IReadOnlyList<PdfHtmlTextBlock> blocks, IReadOnlyList<int>? orders)
    {
        _blocks = blocks;
        _orders = orders;
        _textOnly = orders is not null;
        _p = context;
        _objects = objects;
        _outline = context.Context.Document.Outline.TryGetValue(context.Analysis.PageIndex, out List<OutlineEntry>? o) ? [.. o] : [];
        foreach (OutlineEntry e in _outline)
        {
            _outlineTitles.Add(e.Key);
        }
    }

    private sealed class Flow(SNode node, PdfRectangle bounds)
    {
        internal SNode Node { get; } = node;

        internal PdfRectangle Bounds { get; set; } = bounds;

        /// <summary>For a list joined from several: where its last part stands (a part in the next column is the one the next list goes on from).</summary>
        internal PdfRectangle? Tail { get; set; }

        /// <summary>The quarter turns of the text's direction on the page (see <c>PdfHtmlTextWord.Turn</c>): its lines stack across the box's width when this is odd.</summary>
        internal int Turn { get; set; }
    }

    private double Body => _p.Stats.BodySize;

    internal SPage Build()
    {
        EmitContext c = _p.Context;
        PdfHtmlOptions options = c.Options;
        SNode? header = null;
        SNode? footer = null;
        // The displayed page's box, in the space of the text layer (a page turned by /Rotate has its sides swapped).
        PdfRectangle page = _p.Analysis.Width > 0 && _p.Analysis.Height > 0 ? new PdfRectangle(0, 0, _p.Analysis.Width, _p.Analysis.Height) : c.Document.Document.Pages[_p.Analysis.PageIndex].CropBox;
        if (!_textOnly)
        {
            CutFigures();
        }

        // A whole page is read in flow order with its detected tables; the part of a tagged page its tree leaves out is just those text blocks.
        IEnumerable<(object Item, int Order)> items = _textOnly
            ? _blocks.Select((bl, i) => ((object)bl, _orders![i]))
            : JoinBulletColumns(JoinLabels(JoinCutLines([.. PdfHtmlTables.Flow(_p.Analysis.Text, _p.Analysis.Tables).Select(static x => (x, -1))])));
        items = SplitFurnitureLines(items.ToList(), page, c.Document.Document.Pages[_p.Analysis.PageIndex].Rotate % 180 != 0);
        if (!_textOnly)
        {
            items = SplitSpanningColumns(items.ToList());
        }

        bool first = true;
        bool topIsAlone = false;
        PdfHtmlTextLine? topLine = null;
        SNode? topNode = null;
        foreach ((object item, int order) in items)
        {
            _currentOrder = order;
            c.CancellationToken.ThrowIfCancellationRequested();
            if (item is PdfHtmlTable table)
            {
                first = false;
                AddTable(table);
                continue;
            }

            var block = (PdfHtmlTextBlock)item;
            if (block.Lines.Count == 0)
            {
                continue;
            }

            PdfTextRole role = block.Role;
            if (role == PdfTextRole.Body && TextStats.FurnitureKey(block, page, c.Document.Document.Pages[_p.Analysis.PageIndex].Rotate % 180 != 0) is { } fk && _p.Stats.Furniture.Contains(fk))
            {
                // The text layer of a single page cannot tell what repeats; the document sample can.
                role = fk[0] == 'T' ? PdfTextRole.Header : PdfTextRole.Footer;
            }

            bool furniture = role is PdfTextRole.Header or PdfTextRole.Footer;
            if (furniture && options.HeadersAndFooters == PdfHtmlHeaderFooter.Drop)
            {
                continue;
            }

            if (furniture && options.HeadersAndFooters == PdfHtmlHeaderFooter.Mark)
            {
                bool isHeader = role == PdfTextRole.Header;
                SNode holder = isHeader ? header ??= Furniture("doc-pageheader") : footer ??= Furniture("doc-pagefooter");
                foreach (PdfHtmlTextLine line in block.Lines)
                {
                    SNode p = new("p");
                    FillRuns(p, [line], bold: false);
                    if (p.Runs is { Count: > 0 })
                    {
                        holder.Kids.Add(p);
                    }
                }

                continue;
            }

            // The first text of the page, when it is one line on its own, may be the single row of a table that began on the page before.
            bool candidate = first && !_textOnly && !furniture && block.Lines.Count == 1 && block.Lines[0].Words.Count >= 2 && !block.Lines[0].IsVertical && IsAtTop(block, page, out topIsAlone);
            first = false;
            int flowBefore = _flow.Count;
            foreach (PdfHtmlTextBlock part in _textOnly ? [block] : SplitByFormBoxes(block))
            {
                AddBlock(part, furniture);
            }

            if (candidate && _flow.Count == flowBefore + 1 && _flow[^1].Node.Tag == "p")
            {
                topLine = block.Lines[0];
                topNode = _flow[^1].Node;
            }
        }

        if (header is not null)
        {
            _page.Header.Add(header);
        }

        if (footer is not null)
        {
            _page.Footer.Add(footer);
        }

        MergeLists();
        foreach (Flow f in _flow)
        {
            if (f.Node.Tag is "ul" or "ol")
            {
                FixupLists(f.Node, _markers);
            }
        }

        MergeHeadings();
        MergeBlockContinuations();
        // An item cut by a column break and finished in the next column's paragraph joined its list above; the list that goes on below that paragraph is the same list.
        MergeLists();
        if (!_textOnly)
        {
            PlaceObjects();
        }

        LinkNotes();
        foreach (Flow f in _flow)
        {
            _page.Blocks.Add(f.Node);
        }

        _p.ReportUnplacedLinks();
        if (topLine is not null && topNode is not null && _flow.Any(f => ReferenceEquals(f.Node, topNode)))
        {
            _page.TopLine = new TopLine(topNode, topLine.Words, topIsAlone, BuildTable);
        }

        return _page;
    }

    /// <summary>No other text of the page, apart from running heads, stands higher than the block's line: the line is at the top of the page. <paramref name="alone"/> says that none stands below it either.</summary>
    private bool IsAtTop(PdfHtmlTextBlock block, PdfRectangle page, out bool alone)
    {
        alone = true;
        PdfHtmlTextLine line = block.Lines[0];
        double size = Math.Max(line.Words.Max(static w => w.FontSize), 1);
        bool turned = _p.Context.Document.Document.Pages[_p.Analysis.PageIndex].Rotate % 180 != 0;
        foreach (PdfHtmlTextBlock other in _p.Analysis.Text.Blocks)
        {
            if (ReferenceEquals(other, block) || other.Lines.Count == 0 || other.Role != PdfTextRole.Body)
            {
                continue;
            }

            if (TextStats.FurnitureKey(other, page, turned) is { } key && _p.Stats.Furniture.Contains(key))
            {
                continue;
            }

            if (other.Bounds.Top > line.Bounds.Top + (0.5 * size))
            {
                return false;
            }

            // Text below the line as well: the table, if it goes on, goes on past the line.
            alone &= other.Bounds.Top < line.Bounds.Bottom;
        }

        return true;
    }

    /// <summary>
    /// The boxes of a form (ruled grids that are not tables) each hold one label and room to write. Text of a block that lies in different boxes is cut at the
    /// box edges, so each label is a paragraph of its own rather than a line that runs from one box into the next; boxes read in the order the block met them.
    /// </summary>
    private List<PdfHtmlTextBlock> SplitByFormBoxes(PdfHtmlTextBlock block)
    {
        IReadOnlyList<PdfRectangle> boxes = _p.Analysis.FormBoxes;
        if (boxes.Count == 0 || block.Lines.Count == 0 || block.IsTable)
        {
            return [block];
        }

        var order = new List<int>();
        var groups = new Dictionary<int, List<PdfHtmlTextLine>>();
        foreach (PdfHtmlTextLine line in block.Lines)
        {
            var runs = new List<(int Box, List<PdfHtmlTextWord> Words)>();
            foreach (PdfHtmlTextWord w in line.Words)
            {
                int box = BoxOf(boxes, w.Bounds);
                if (runs.Count == 0 || runs[^1].Box != box)
                {
                    int seen = runs.FindIndex(r => r.Box == box);
                    if (seen >= 0)
                    {
                        runs[seen].Words.Add(w);
                        continue;
                    }

                    runs.Add((box, []));
                }

                runs[^1].Words.Add(w);
            }

            foreach ((int box, List<PdfHtmlTextWord> words) in runs)
            {
                PdfHtmlTextLine piece = runs.Count == 1 ? line : new PdfHtmlTextLine(words, Bounds(words), line.Direction, line.IsVertical);
                if (!groups.TryGetValue(box, out List<PdfHtmlTextLine>? list))
                {
                    list = [];
                    groups[box] = list;
                    order.Add(box);
                }

                list.Add(piece);
            }
        }

        if (order.Count == 1)
        {
            return [block];
        }

        var parts = new List<PdfHtmlTextBlock>(order.Count);
        foreach (int box in order)
        {
            List<PdfHtmlTextLine> lines = groups[box];
            parts.Add(new PdfHtmlTextBlock(lines, Bounds(lines.Select(static l => l.Bounds)), block.Role, false) { Kind = block.Kind });
        }

        return parts;
    }

    private static int BoxOf(IReadOnlyList<PdfRectangle> boxes, PdfRectangle word)
    {
        double cx = (word.Left + word.Right) / 2;
        double cy = (word.Bottom + word.Top) / 2;
        for (int i = 0; i < boxes.Count; i++)
        {
            PdfRectangle r = boxes[i];
            if (cx >= r.Left - 0.5 && cx <= r.Right + 0.5 && cy >= r.Bottom - 0.5 && cy <= r.Top + 0.5)
            {
                return i;
            }
        }

        return -1;
    }

    private static PdfRectangle Bounds(List<PdfHtmlTextWord> words) => Bounds(words.Select(static w => w.Bounds));

    private static PdfRectangle Bounds(IEnumerable<PdfRectangle> rects)
    {
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (PdfRectangle x in rects)
        {
            l = Math.Min(l, x.Left);
            b = Math.Min(b, x.Bottom);
            r = Math.Max(r, x.Right);
            t = Math.Max(t, x.Top);
        }

        return new PdfRectangle(l, b, r, t);
    }

    private static SNode Furniture(string role)
    {
        var n = new SNode("div");
        n.Set("role", role);
        n.Set("class", role == "doc-pageheader" ? "header" : "footer");
        return n;
    }

    // ------------------------------------------------------------------ blocks

    private void AddBlock(PdfHtmlTextBlock block, bool keptFurniture = false)
    {
        List<PdfHtmlTextLine> whole = [.. block.Lines.Where(l => l.Words.Count > 0 && !_figureLines.Contains(l))];
        List<PdfHtmlTextLine> lines = JoinRaisedLabels(SplitAtBullets(whole));
        if (lines.Count == 0)
        {
            return;
        }

        // The two halves of a line cut at a far-off bullet sit side by side by construction: they are a title and a list, not scraps of one curve.
        if (IsFragmentedArc(lines) && (ReferenceEquals(lines, whole) || IsFragmentedArc(whole)))
        {
            // Text set along a curve or a slant comes out of the text layer as overlapping scraps of a line. Read in order they are noise, so the scraps are
            // kept as text for find and copy but hidden from assistive technology, and they are not a paragraph.
            var decor = new SNode("div");
            decor.Set("class", "decoration").Set("aria-hidden", "true");
            var p = new SNode("p");
            FillRuns(p, lines, bold: false);
            if (p.Runs is { Count: > 0 })
            {
                decor.Kids.Add(p);
                p.Size = lines.Max(static l => l.Bounds.Top - l.Bounds.Bottom);
                FlowAdd(decor, lines);
            }

            return;
        }

        foreach ((List<PdfHtmlTextLine> part, bool perLine) in SplitColumns(lines))
        {
            if (perLine)
            {
                foreach (PdfHtmlTextLine l in part)
                {
                    int before = _flow.Count;
                    AddLines(block, [l], keptFurniture);
                    for (int f = before; f < _flow.Count; f++)
                    {
                        // An entry of a list of names is its own paragraph, whatever stands next to it.
                        _flow[f].Node.Entry = true;
                        if (_flow[f].Node.IsHeading)
                        {
                            _flow[f].Node.Tag = "p";
                        }
                    }
                }
            }
            else
            {
                AddLines(block, part, keptFurniture);
            }
        }
    }

    private void AddLines(PdfHtmlTextBlock block, List<PdfHtmlTextLine> lines, bool keptFurniture)
    {
        var profiles = new LineProfile[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            profiles[i] = LineProfile.Of(lines[i]);
        }

        // A line that is exactly an outline entry's title is a heading whatever its look: it stands alone.
        var titled = new bool[lines.Count];
        if (_outline.Count > 0)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string key = DocumentContext.NormalizeKey(lines[i].Text);
                titled[i] = key.Length > 0 && _outline.Exists(e => e.Key == key);
            }
        }

        double blockEnd = lines.Max(End);
        int start = 0;
        for (int i = 1; i <= lines.Count; i++)
        {
            if (i == lines.Count || titled[i - 1] || titled[i] || StyleBreak(profiles[i - 1], profiles[i]) && !BoldWrapsIntoPlain(lines[i - 1], lines[i], profiles[i - 1], profiles[i], blockEnd))
            {
                AddSegment(block, lines, profiles, start, i, keptFurniture);
                start = i;
            }
        }
    }

    /// <summary>
    /// True for a block whose lines each overlap the next one in height, the lines standing apart sideways (at least two lines, each pair overlapping by
    /// at least 40 % of the smaller height and sharing less than a fifth of the width): pieces of one line of text drawn along a curve.
    /// </summary>
    private static bool IsFragmentedArc(List<PdfHtmlTextLine> lines)
    {
        if (lines.Count < 2 || lines.Count > 8)
        {
            return false;
        }

        // Lines of text that run sideways on the page stand apart sideways and overlap in height as a matter of course: they are lines, not scraps.
        if (lines.Any(static l => l.Words.Count > 0 && l.Words[0].Turn != 0))
        {
            return false;
        }

        for (int i = 0; i + 1 < lines.Count; i++)
        {
            PdfRectangle a = lines[i].Bounds;
            PdfRectangle b = lines[i + 1].Bounds;
            double h = Math.Min(a.Top - a.Bottom, b.Top - b.Bottom);
            double v = Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom);
            double shared = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
            double w = Math.Min(a.Right - a.Left, b.Right - b.Left);
            // Pieces of a line on a slant overlap a little sideways where a piece ends under the start of the next. They are told from stacked lines by their
            // order: each piece starts further along the slant, left and lower (or right and higher) than the one before.
            double cax = (a.Left + a.Right) / 2;
            double cbx = (b.Left + b.Right) / 2;
            double cay = (a.Top + a.Bottom) / 2;
            double cby = (b.Top + b.Bottom) / 2;
            bool slanted = lines.Count >= 3 && (cax - cbx) * (cay - cby) > 0 && (i == 0 || (cax - ((lines[i - 1].Bounds.Left + lines[i - 1].Bounds.Right) / 2)) * (cbx - cax) > 0);
            if (lines[i].IsVertical || lines[i + 1].IsVertical || h <= 0 || v < h * 0.4 || shared > w * (slanted ? 0.6 : 0.2))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The cells of a line: its words cut where the gap is at least two and a half times the type size (a column gutter, not a word space).</summary>
    private static List<List<PdfHtmlTextWord>> CellsOf(PdfHtmlTextLine line)
    {
        var cells = new List<List<PdfHtmlTextWord>> { new() };
        if (line.IsVertical || line.Direction != PdfTextDirection.LeftToRight)
        {
            cells[0].AddRange(line.Words);
            return cells;
        }

        for (int i = 0; i < line.Words.Count; i++)
        {
            PdfHtmlTextWord w = line.Words[i];
            if (i > 0)
            {
                double size = Math.Max(w.FontSize, 1);
                if (w.Bounds.Left - line.Words[i - 1].Bounds.Right >= size * 2.5)
                {
                    cells.Add([]);
                }
            }

            cells[^1].Add(w);
        }

        return cells;
    }

    /// <summary>
    /// Lines that the text layer kept in one block although each is two or three columns wide (a two-column list of names, a credits list), at least three in a
    /// row with their columns at the same places, are read column by column, as a reader does: the first column down, then the next. A column of short entries
    /// has each entry as a paragraph of its own; a column of longer text flows as paragraphs. Blocks of one line each (a form's label and value) are not touched.
    /// </summary>
    private static List<(List<PdfHtmlTextLine> Lines, bool PerLine)> SplitColumns(List<PdfHtmlTextLine> lines)
    {
        var result = new List<(List<PdfHtmlTextLine>, bool)>();
        var plain = new List<PdfHtmlTextLine>();
        var cells = lines.Select(CellsOf).ToList();
        int i = 0;
        while (i < lines.Count)
        {
            int k = cells[i].Count;
            int j = i + 1;
            if (k is >= 2 and <= 4)
            {
                while (j < lines.Count && cells[j].Count == k && Aligned(cells[i], cells[j]))
                {
                    j++;
                }
            }

            if (j - i >= 3 && k >= 2 && HasNumberColumn(cells, i, j, k))
            {
                // Titles with page numbers (a table of contents, a price list) are rows read across, not columns.
                j = i + 1;
            }

            // A first column of bullets and nothing else is the markers of a list, with its text in the second: rows read across, not columns.
            if (j - i >= 3 && Enumerable.Range(i, j - i).All(r => cells[r][0].Count == 1 && cells[r][0][0].Text.Length == 1 && IsBulletChar(cells[r][0][0].Text[0])))
            {
                j = i + 1;
            }

            if (j - i < 3 || k < 2)
            {
                plain.Add(lines[i]);
                i++;
                continue;
            }

            if (plain.Count > 0)
            {
                result.Add((plain, false));
                plain = [];
            }

            for (int c = 0; c < k; c++)
            {
                var col = new List<PdfHtmlTextLine>(j - i);
                bool shortEntries = true;
                for (int r = i; r < j; r++)
                {
                    List<PdfHtmlTextWord> w = cells[r][c];
                    double l = w.Min(static x => x.Bounds.Left);
                    double b = w.Min(static x => x.Bounds.Bottom);
                    double rt = w.Max(static x => x.Bounds.Right);
                    double t = w.Max(static x => x.Bounds.Top);
                    col.Add(new PdfHtmlTextLine(w, new PdfRectangle(l, b, rt, t), lines[r].Direction, false));
                    shortEntries &= w.Count <= 8 && string.Join(' ', w.Select(static x => x.Text)).Length <= 50;
                }

                result.Add((col, shortEntries));
            }

            i = j;
        }

        if (plain.Count > 0)
        {
            result.Add((plain, false));
        }

        return result;
    }

    /// <summary>True when one column of the rows from..to is made only of numbers (digits and number punctuation): the rows are label and value, read across.</summary>
    private static bool HasNumberColumn(List<List<List<PdfHtmlTextWord>>> cells, int from, int to, int k)
    {
        for (int c = 0; c < k; c++)
        {
            bool numeric = true;
            for (int r = from; r < to && numeric; r++)
            {
                foreach (PdfHtmlTextWord w in cells[r][c])
                {
                    foreach (char ch in w.Text)
                    {
                        if (!char.IsDigit(ch) && ch is not ('.' or ',' or '-' or '%' or '$' or ' '))
                        {
                            numeric = false;
                            break;
                        }
                    }

                    if (!numeric)
                    {
                        break;
                    }
                }
            }

            if (numeric)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Aligned(List<List<PdfHtmlTextWord>> a, List<List<PdfHtmlTextWord>> b)
    {
        for (int c = 1; c < a.Count; c++)
        {
            double size = Math.Max(a[c][0].FontSize, 1);
            if (Math.Abs(a[c][0].Bounds.Left - b[c][0].Bounds.Left) > size * 2)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when a bold line that fills the column (the next line's first word would not have fitted) goes on in a line of the same size that is not bold,
    /// directly under it: the end of one bold paragraph set partly in a fallback font that has no bold face, not a bold lead-in followed by plain text.
    /// </summary>
    private static bool BoldWrapsIntoPlain(PdfHtmlTextLine p, PdfHtmlTextLine c, LineProfile pp, LineProfile cp, double blockEnd)
    {
        if (!pp.Bold || cp.Bold || Math.Abs(pp.Size - cp.Size) > 0.5 || p.Words.Count == 0 || c.Words.Count == 0 || p.IsVertical || c.IsVertical
            || p.Direction != PdfTextDirection.LeftToRight || c.Direction != PdfTextDirection.LeftToRight || EndsTerminal(p.Text) || p.Bounds.Top - c.Bounds.Top > pp.Size * 1.6)
        {
            return false;
        }

        double next = c.Words[0].Bounds.Right - c.Words[0].Bounds.Left;
        return End(p) + next + pp.Size * 0.3 >= blockEnd && End(c) - Start(c) <= End(p) - Start(p);
    }

    private static bool StyleBreak(LineProfile a, LineProfile b)
    {
        if (a.Chars == 0 || b.Chars == 0)
        {
            return false;
        }

        if (Math.Abs(a.Size - b.Size) > Math.Max(0.75, 0.08 * Math.Max(a.Size, b.Size)))
        {
            return true;
        }

        // A bold line next to a regular one is a heading or a run-in label, not more of the same paragraph; but a regular size change inside a bold paragraph is not a break.
        return a.Bold != b.Bold && (a.Bold ? a.Chars <= 160 : b.Chars <= 160);
    }

    private void AddSegment(PdfHtmlTextBlock block, List<PdfHtmlTextLine> all, LineProfile[] profiles, int from, int to, bool keptFurniture)
    {
        var lines = new List<PdfHtmlTextLine>(to - from);
        for (int i = from; i < to; i++)
        {
            lines.Add(all[i]);
        }

        LineProfile first = profiles[from];
        int chars = 0;
        bool allBold = true;
        double size = 0;
        for (int i = from; i < to; i++)
        {
            chars += profiles[i].Chars;
            allBold &= profiles[i].Bold;
            size = Math.Max(size, profiles[i].Size);
        }

        _ = first;
        int level = HeadingLevel(lines, size, allBold, chars, block, from > 0 || to < all.Count);
        if (level > 0 && IsCoverStack(lines, size, DocumentContext.NormalizeKey(string.Join(' ', lines.Select(static l => l.Text)))))
        {
            // Tall stacks of lines (a cover's title, subtitle and author, an address) are not one heading; the paragraph rules cut them where a line was ended on purpose.
            level = 0;
        }

        if (level > 0)
        {
            SNode h = new("h" + RunBuilder.Num(level));
            FillRuns(h, lines, bold: false, stripBold: true);
            if (h.Runs is { Count: > 0 })
            {
                SetDir(h, lines);
                h.Size = size;
                h.Left = Start(lines[0]);
                FlowAdd(h, lines);
            }

            return;
        }

        // A column of bullets next to a column of text reads to the text layer as a two-column table; every row opening with a bullet makes it a list.
        if (block.IsTable && !(lines.Count >= 2 && lines.All(l => StartsWithMarker(l, out Marker? bm) && bm is { Style: '*' })))
        {
            AddTableBlock(lines);
            return;
        }

        // A running head or foot that is kept in the flow is not small print that belongs to a note.
        if (!keptFurniture && IsNote(block, lines, size))
        {
            AddNote(lines, size);
            return;
        }

        AddBody(lines, size);
    }

    /// <summary>
    /// Written for a block OnePDF flagged as a table: its lines as rows of text, one paragraph each. A table detector replaces the body of this method
    /// and returns table nodes through <c>FlowAdd</c>.
    /// </summary>
    private void AddTableBlock(List<PdfHtmlTextLine> lines)
    {
        foreach (PdfHtmlTextLine line in lines)
        {
            var row = new SNode("p");
            row.Set("class", "row");
            FillRuns(row, [line], bold: false);
            if (row.Runs is { Count: > 0 })
            {
                FlowAdd(row, [line]);
            }
        }
    }

    /// <summary>
    /// True for at least three lines that, joined, would be too tall to be a heading (the same bound <see cref="TooTallForHeading"/> uses): a cover's
    /// title, subtitle and author, or an address, each line meant, or running text set a little large. They go to the paragraph rules. An outline title is never one.
    /// </summary>
    private bool IsCoverStack(List<PdfHtmlTextLine> lines, double size, string key)
    {
        if (lines.Count < 3 || _outlineTitles.Contains(key) || _outline.Exists(e => e.Key == key))
        {
            return false;
        }

        double top = lines.Max(static l => l.Bounds.Top);
        double bottom = lines.Min(static l => l.Bounds.Bottom);
        return (top - bottom) / (size * 1.1) > 3.2;
    }

    private static readonly HashSet<string> OpenEndWords = new(StringComparer.Ordinal)
    {
        "be", "is", "are", "was", "were", "the", "a", "an", "of", "to", "and", "or", "that", "which", "as", "by", "in", "on", "for", "with", "if", "than", "such", "has", "have",
    };

    /// <summary>True when the word is a short function word that a sentence's first half ends on and a title does not (lower case, so a title's own "A" or "The" is no evidence).</summary>
    private static bool OpenPhraseEnd(string word) => OpenEndWords.Contains(word);

    private int HeadingLevel(List<PdfHtmlTextLine> lines, double size, bool allBold, int chars, PdfHtmlTextBlock block, bool partOfBlock)
    {
        _ = block;
        _ = partOfBlock;
        string whole = DocumentContext.NormalizeKey(string.Join(' ', lines.Select(static l => l.Text)));
        if (whole.Length == 0)
        {
            return 0;
        }

        // A bullet, a rule of dashes or another mark that is no text at all heads nothing.
        if (!whole.Any(char.IsLetterOrDigit))
        {
            return 0;
        }

        int at = _outline.FindIndex(e => e.Key == whole);
        if (at >= 0 && lines.Count <= 6)
        {
            int level = Math.Clamp(_outline[at].Level, 1, 6);
            _outline.RemoveAt(at);
            return level;
        }

        if (lines.Count <= 2 && chars <= 160 && size >= Body * 0.97 && !EndsSentence(whole) && !block.IsTable && NumberedColouredLabel(lines) is int depth)
        {
            // Section "1." is a top-level heading unless the document has larger headings above it (its title), which then rank before it.
            return Math.Clamp(depth + _p.Stats.TiersAbove(size), 1, 6);
        }

        // A line that stops on a word no title ends on ("... is said to be") leads into what follows it, a list or a displayed statement: it is text.
        if (lines.Count == 1 && lines[0].Words.Count >= 5 && OpenPhraseEnd(lines[0].Words[^1].Text))
        {
            return 0;
        }

        // An address is not a title, however large or bold it is set (the DOI banner of a paper).
        if (lines.Count == 1 && lines[0].Words.Count == 1 && IsAddress(lines[0].Words[0].Text))
        {
            return 0;
        }

        bool marked = StartsWithMarker(lines[0], out Marker? lead);
        if (lines.Count > 4 || chars > 250 || marked && size < Body * 1.12 && !(allBold && lead is { Style: not '*' }))
        {
            return 0;
        }

        // A slide has one title: the largest text on the page. Its other text is large because slides are read from afar, not because it heads anything.
        if (IsSlidePage())
        {
            // A slide's title sits in the top band of the slide and is set a little larger than, or bolder than, the slide's body text. Slides are read from afar,
            // so their body text is large and the document's body size is itself large: a title only 4 % above it still heads the slide, and a statistic or a
            // quotation set larger than the title lower on the slide does not take the title's place.
            if (lines.Count <= 3 && lines[0].Bounds.Top >= _p.Analysis.Height * 0.86 && (size >= Body * 1.04 || allBold && size >= Body * 0.97))
            {
                return 2;
            }

            return size >= Body * 1.12 && size >= PageMaxSize() * 0.85 && lines.Count <= 3 && lines[0].Bounds.Top >= _p.Analysis.Height * 0.6 && !HasTopBandTitle() ? 2 : 0;
        }

        if (size >= Body * 1.12)
        {
            return _p.Stats.LevelOf(size, allBold);
        }

        if (allBold && size >= Body * 0.97 && lines.Count <= 2 && chars <= 160 && !EndsSentence(whole) && !block.IsTable && !LabelThenBoldValue(lines[0]))
        {
            return _p.Stats.LevelOf(size, true);
        }

        return 0;
    }

    /// <summary>True for a web address, a DOI link or an e-mail address standing alone.</summary>
    internal static bool IsAddress(string t) =>
        t.Contains("://", StringComparison.Ordinal) || t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) || t.Contains('@') && t.Contains('.');

    /// <summary>
    /// True when a line opens in regular weight and goes on in bold after a label ("License: <b>CC BY 4.0</b>"): a field and its value, not a heading, even when
    /// most of its characters are bold. The label is two or more words or ends in a colon.
    /// </summary>
    private static bool LabelThenBoldValue(PdfHtmlTextLine line)
    {
        int prefix = 0;
        foreach (PdfHtmlTextWord w in line.Words)
        {
            if (w.IsBold)
            {
                // The label's colon may be drawn in the value's font (a fallback font that lacks it): it then stands as the first bold word, glued to or
                // apart from the label.
                bool colonFirst = w.Text.Length > 0 && w.Text[0] is ':' or '：';
                return prefix >= 1 && (prefix >= 2 || colonFirst || line.Words[prefix - 1].Text.EndsWith(':') || line.Words[prefix - 1].Text.EndsWith('：'));
            }

            prefix++;
        }

        return false;
    }

    /// <summary>
    /// The depth of a section number ("2." is 1, "1.2.1" is 3) when the lines open with one, are set in a colour of their own and have some bold: a numbered heading
    /// that is body-sized and told apart by its colour. Null otherwise.
    /// </summary>
    private static int? NumberedColouredLabel(List<PdfHtmlTextLine> lines)
    {
        PdfHtmlTextWord first = lines[0].Words[0];
        string t = first.Text.TrimEnd('.');
        if (t.Length == 0 || t.Length > 12 || first.Text.Length > 12)
        {
            return null;
        }

        int parts = 1;
        bool digit = false;
        foreach (char c in t)
        {
            if (char.IsAsciiDigit(c))
            {
                digit = true;
            }
            else if (c == '.' && digit)
            {
                parts++;
                digit = false;
            }
            else
            {
                return null;
            }
        }

        if (!digit)
        {
            return null;
        }

        int chromatic = 0;
        int total = 0;
        bool bold = false;
        foreach (PdfHtmlTextLine l in lines)
        {
            foreach (PdfHtmlTextWord w in l.Words)
            {
                total += w.Text.Length;
                bold |= w.IsBold;
                int c = w.FillColor;
                if (c >= 0 && Math.Max(c >> 16 & 255, Math.Max(c >> 8 & 255, c & 255)) - Math.Min(c >> 16 & 255, Math.Min(c >> 8 & 255, c & 255)) >= 48)
                {
                    chromatic += w.Text.Length;
                }
            }
        }

        return bold && total > 0 && chromatic * 2 >= total ? parts : null;
    }

    private bool LettersAcrossPages(Marker m) =>
        m.Style == 'a' && m.Text.Length == 2 && (_p.Stats.LetterLabels.Contains((char)(m.Text[0] - 1)) || _p.Stats.LetterLabels.Contains((char)(m.Text[0] + 1)));

    private List<(int Value, double Left)>? _pageNumbers;

    /// <summary>
    /// True when the page also holds the number before or after this one, opening a line at the same margin: the items of one numbered list that a page
    /// layout set in blocks of their own (a reference list cut by figures, steps separated by displays). A number with no such neighbour is more likely
    /// a paragraph that starts with a number.
    /// </summary>
    private bool NumbersBesideEachOther(Marker m)
    {
        if (m.Style != '1')
        {
            return false;
        }

        if (_pageNumbers is null)
        {
            _pageNumbers = [];
            foreach (PdfHtmlTextBlock b in _blocks)
            {
                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    if (StartsWithMarker(l, out Marker? mk) && mk is { Style: '1' })
                    {
                        _pageNumbers.Add((mk.Value, mk.Left));
                    }
                }
            }
        }

        foreach ((int value, double left) in _pageNumbers)
        {
            if ((value == m.Value - 1 || value == m.Value + 1) && Math.Abs(left - m.Left) <= 3)
            {
                return true;
            }
        }

        return false;
    }

    private HashSet<(char Style, int Value)>? _pageMarkers;

    /// <summary>
    /// The lettered and roman markers that open a line anywhere on the page. Items "a." to "d." each set in a block of their own are still one list: a marker
    /// counts as one when the page also holds the marker before or after it, where an initial ("J. Smith") has no such neighbour.
    /// </summary>
    private HashSet<(char Style, int Value)> PageMarkers()
    {
        if (_pageMarkers is null)
        {
            _pageMarkers = [];
            foreach (PdfHtmlTextBlock b in _blocks)
            {
                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    if (StartsWithMarker(l, out Marker? mk) && mk is { Style: not ('1' or '*') })
                    {
                        _pageMarkers.Add((mk.Style, mk.Value));
                    }
                }
            }
        }

        return _pageMarkers;
    }

    private double _pageMax = -1;

    // Landscape pages with little text on them (slides and posters) are laid out to be read from a distance.
    /// <summary>True when a line in the slide's top band is set larger than the body text (or in bold at its size): the slide's title, which the largest text lower down must not replace.</summary>
    private bool HasTopBandTitle()
    {
        foreach (PdfHtmlTextBlock b in _p.Analysis.Text.Blocks)
        {
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                if (l.Bounds.Top >= _p.Analysis.Height * 0.86 && !b.IsTable && b.Role == PdfTextRole.Body)
                {
                    LineProfile lp = LineProfile.Of(l);
                    if (lp.Chars >= 3 && (lp.Size >= Body * 1.04 || lp.Bold && lp.Size >= Body * 0.97))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // A slide is made wide. A portrait page shown turned (/Rotate) or one whose text is set sideways is a page laid out for reading, not a slide.
    private bool IsSlidePage() => _p.Analysis.Width >= _p.Analysis.Height * 1.3 && _p.Analysis.Page.Rotate % 360 == 0 && _p.Analysis.Text.Blocks.Sum(static b => b.Lines.Sum(static l => l.Words.Count)) <= 400
        && !_p.Analysis.Text.Blocks.Any(static b => b.Lines.Any(static l => l.Words.Count > 0 && l.Words[0].Turn != 0));

    private double PageMaxSize()
    {
        if (_pageMax < 0)
        {
            _pageMax = 0;
            foreach (PdfHtmlTextBlock b in _p.Analysis.Text.Blocks)
            {
                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    _pageMax = Math.Max(_pageMax, LineProfile.Of(l).Size);
                }
            }
        }

        return _pageMax;
    }

    private static bool EndsSentence(string text)
    {
        char c = text[^1];
        return c is '.' or '!' or '?' or '\u3002' or ',' or ';' or ':' or '\uFF1A';
    }

    // ------------------------------------------------------------------ body text: paragraphs and lists

    private sealed class Unit
    {
        internal List<PdfHtmlTextLine> Lines { get; } = [];

        internal Marker? Marker { get; set; }

        /// <summary>The unit is a line ended on purpose (an entry of a stack of short lines): it is never joined to its neighbours as cut text.</summary>
        internal bool Entry { get; set; }
    }

    private sealed record Marker(bool Ordered, char Style, int Value, int Words, double Left, string Text);

    private readonly Dictionary<SNode, Marker> _markers = new(ReferenceEqualityComparer.Instance);

    private void AddBody(List<PdfHtmlTextLine> lines, double size)
    {
        List<Unit> units = SplitUnits(lines, size);
        // Alphabetic and roman markers are easily an initial ("J. Smith"): only a run of them in sequence is a list.
        for (int i = 0; i < units.Count; i++)
        {
            Marker? m = units[i].Marker;
            if (m is null || m.Style == '1' || m.Style == '*')
            {
                continue;
            }

            bool neighbour = i + 1 < units.Count && units[i + 1].Marker is { } n && n.Style == m.Style && n.Value == m.Value + 1
                || i > 0 && units[i - 1].Marker is { } pr && pr.Style == m.Style && pr.Value == m.Value - 1
                || PageMarkers().Contains((m.Style, m.Value - 1)) || PageMarkers().Contains((m.Style, m.Value + 1))
                || LettersAcrossPages(m);
            if (!neighbour)
            {
                units[i].Marker = null;
            }
        }

        var stack = new List<(SNode List, double Left, bool Ordered, char Style, SNode? LastItem)>();
        var topLevel = new List<(SNode Node, PdfRectangle Bounds)>();

        void Grow(int index, List<PdfHtmlTextLine> ls)
        {
            PdfRectangle b = Bounds(ls);
            topLevel[index] = (topLevel[index].Node, Union(topLevel[index].Bounds, b));
        }

        foreach (Unit u in units)
        {
            if (u.Marker is null)
            {
                stack.Clear();
                SNode p = MakeParagraph(u.Lines, size);
                p.Entry = u.Entry;
                if (p.Runs is { Count: > 0 })
                {
                    topLevel.Add((p, Bounds(u.Lines)));
                }

                continue;
            }

            Marker m = u.Marker;
            const double tol = 3;
            while (stack.Count > 0 && m.Left < stack[^1].Left - tol)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            if (stack.Count > 0 && Math.Abs(m.Left - stack[^1].Left) <= tol && (stack[^1].Ordered != m.Ordered || stack[^1].Style != m.Style && m.Ordered))
            {
                // Same indent, other kind of list: the old list ends and a new one starts beside it.
                stack.RemoveAt(stack.Count - 1);
                stack.Add(NewList(stack, topLevel, m, u.Lines));
            }
            else if (stack.Count == 0 || m.Left > stack[^1].Left + tol)
            {
                stack.Add(NewList(stack, topLevel, m, u.Lines));
            }

            (SNode list, double left, bool ordered, char style, SNode? _) = stack[^1];
            SNode item = new("li");
            SNode text = new("");
            FillItemRuns(text, u, m);
            item.Kids.Add(text);
            item.Size = size;
            list.Kids.Add(item);
            _markers[item] = m;
            list.NextNumber = m.Value + 1;
            stack[^1] = (list, left, ordered, style, item);
            int root = topLevel.FindIndex(t => t.Node == stack[0].List);
            if (root >= 0)
            {
                Grow(root, u.Lines);
            }
        }

        foreach ((SNode n, PdfRectangle bounds) in topLevel)
        {
            if (n.Tag is "ul" or "ol")
            {
                n.Left = ListLeft(n, _markers);
            }

            FlowAdd(n, bounds);
        }
    }

    private static PdfRectangle Bounds(IReadOnlyList<PdfHtmlTextLine> lines)
    {
        double l = double.MaxValue;
        double b = double.MaxValue;
        double r = double.MinValue;
        double t = double.MinValue;
        foreach (PdfHtmlTextLine line in lines)
        {
            l = Math.Min(l, line.Bounds.Left);
            r = Math.Max(r, line.Bounds.Right);
            b = Math.Min(b, line.Bounds.Bottom);
            t = Math.Max(t, line.Bounds.Top);
        }

        return new PdfRectangle(l, b, r, t);
    }

    private static PdfRectangle Union(PdfRectangle a, PdfRectangle b) =>
        new(Math.Min(a.Left, b.Left), Math.Min(a.Bottom, b.Bottom), Math.Max(a.Right, b.Right), Math.Max(a.Top, b.Top));

    private static double ListLeft(SNode list, Dictionary<SNode, Marker> markers) => list.Kids.Count > 0 && markers.TryGetValue(list.Kids[0], out Marker? m) ? m.Left : 0;

    private static (SNode List, double Left, bool Ordered, char Style, SNode? LastItem) NewList(
        List<(SNode List, double Left, bool Ordered, char Style, SNode? LastItem)> stack, List<(SNode Node, PdfRectangle Bounds)> topLevel, Marker m, List<PdfHtmlTextLine> lines)
    {
        SNode list = new(m.Ordered ? "ol" : "ul");
        if (m.Ordered)
        {
            if (m.Value != 1)
            {
                list.Set("start", RunBuilder.Num(m.Value));
            }

            string? type = m.Style switch { 'a' => "a", 'A' => "A", 'i' => "i", 'I' => "I", _ => null };
            if (type is not null)
            {
                list.Set("type", type);
            }
        }

        if (stack.Count == 0)
        {
            topLevel.Add((list, Bounds(lines)));
        }
        else
        {
            (SNode parent, double _, bool _, char _, SNode? last) = stack[^1];
            (last ?? parent).Kids.Add(list);
        }

        return (list, m.Left, m.Ordered, m.Style, null);
    }

    /// <summary>
    /// A list of one item whose number is not 1 (or that is alphabetic) is more likely a paragraph that starts with a number: it is written as one,
    /// with its marker put back in front of the text.
    /// </summary>
    private void FixupLists(SNode root, Dictionary<SNode, Marker> markers)
    {
        var stack = new Stack<(SNode Parent, SNode Node)>();
        stack.Push((root, root));
        while (stack.Count > 0)
        {
            (SNode _, SNode n) = stack.Pop();
            foreach (SNode k in n.Kids)
            {
                stack.Push((n, k));
            }

            if (n.Tag == "ol" && n.Kids.Count == 1 && markers.TryGetValue(n.Kids[0], out Marker? m) && (m.Value != 1 || m.Style != '1') && !LettersAcrossPages(m) && !NumbersBesideEachOther(m))
            {
                SNode li = n.Kids[0];
                n.Tag = "div";
                n.Attrs = null;
                li.Tag = "p";
                if (li.Kids.Count > 0 && li.Kids[0].Runs is { Count: > 0 } runs)
                {
                    li.Runs = runs;
                    li.Kids.RemoveAt(0);
                    runs[0].Text = m.Text + " " + runs[0].Text;
                }
            }
        }
    }

    private void FillItemRuns(SNode text, Unit u, Marker m)
    {
        var runs = new List<SRun>();
        var rb = new RunBuilder(runs, _p.Stats.Vocabulary);
        bool firstLine = true;
        foreach (PdfHtmlTextLine line in u.Lines)
        {
            int id = _p.NextLine();
            double lineSize = LineProfile.Of(line).Size;
            int skip = firstLine ? m.Words : 0;
            bool glued = firstLine && m.Words == 0;
            firstLine = false;
            int index = 0;
            foreach (PdfHtmlTextWord w in line.Words)
            {
                if (index++ < skip)
                {
                    continue;
                }

                if (glued && index == 1)
                {
                    // A bullet stuck to the first word: the word without it.
                    string rest = w.Text[m.Text.Length..];
                    if (rest.Length > 0)
                    {
                        rb.AddText(rest, id, false, _p.StyleOf(w, line, lineSize));
                    }

                    continue;
                }

                rb.Add(w, id, _p.StyleOf(w, line, lineSize));
            }
        }

        text.Runs = runs;
        ClearUniformStyle(runs);
    }

    private List<Unit> SplitUnits(List<PdfHtmlTextLine> lines, double size)
    {
        var units = new List<Unit>();
        double typical = TypicalPitch(lines, size);
        double minStart = double.MaxValue;
        double maxEnd = double.MinValue;
        foreach (PdfHtmlTextLine l in lines)
        {
            minStart = Math.Min(minStart, Start(l));
            maxEnd = Math.Max(maxEnd, End(l));
        }

        // Where a line that fills the column ends: the line ends of a wrapped paragraph reach it, give or take the word that did not fit.
        double edge = maxEnd;
        if (lines.Count >= 4)
        {
            double[] ends = [.. lines.Select(End).Order()];
            edge = ends[(int)(0.85 * (ends.Length - 1))];
        }

        Unit? cur = null;
        PdfHtmlTextLine? prev = null;
        bool hangingBlock = IsHangingBlock(lines, size, minStart, edge, out double indent, out int pairs, out int fullPairs) || pairs >= 1 && fullPairs == pairs && PageHangs(minStart, indent, size);
        bool[] centredStack = CentredStacks(lines, size);
        bool shortStack = IsShortLineStack(lines, size, minStart, maxEnd);
        for (int li = 0; li < lines.Count; li++)
        {
            PdfHtmlTextLine line = lines[li];
            Marker? marker = StartsWithMarker(line, out Marker? mk) ? mk : null;
            bool isNew = cur is null || marker is not null || shortStack || li > 0 && centredStack[li] && centredStack[li - 1] && prev!.Words.Count > 0 && line.Words.Count > 0 && Math.Abs(prev.Bounds.Top - line.Bounds.Top) < size * 4 || ParagraphBreak(prev!, line, li + 1 < lines.Count ? lines[li + 1] : null, cur, typical, size, minStart, maxEnd, edge, hangingBlock);
            if (isNew)
            {
                cur = new Unit { Marker = marker, Entry = shortStack };
                units.Add(cur);
            }

            cur!.Lines.Add(line);
            prev = line;
        }

        return units;
    }

    /// <summary>
    /// True for two to eight lines at one margin, each a short capitalised line without a sentence end or a label and colon (a record of fields reads as one), the longest well short of the width that running text
    /// in the document reaches (<see cref="TextStats.BodyMeasure"/>): an address, a list of names or titles, each line meant. Wrapped text would have used the
    /// room, and its lines go on in lower case.
    /// </summary>
    private bool IsShortLineStack(List<PdfHtmlTextLine> lines, double size, double minStart, double maxEnd)
    {
        double measure = _p.Stats.BodyMeasure;
        if (lines.Count is < 2 or > 8 || measure <= 0 || maxEnd - minStart > measure * 0.6)
        {
            return false;
        }

        foreach (PdfHtmlTextLine l in lines)
        {
            string t = l.Text.TrimEnd();
            if (l.IsVertical || l.Direction != PdfTextDirection.LeftToRight || l.Words.Count == 0 || Math.Abs(Start(l) - minStart) > size * 0.5
                || !(char.IsUpper(FirstChar(t)) || char.IsDigit(FirstChar(t))) || t.Length == 0 || t[^1] is '.' or '-' or ',' or ';' or ':' || t.Contains(": ", StringComparison.Ordinal) || StartsWithMarker(l, out Marker? sm) && sm is { Style: '*' or '1' })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when the block is made of entries whose first line stands at the margin and whose other lines are indented (a reference list): the line before an
    /// indented line is a full line that goes on. With a first-line indent, the line before is the short last line of the paragraph before.
    /// </summary>
    private static bool IsHangingBlock(List<PdfHtmlTextLine> lines, double size, double minStart, double edge, out double indent, out int pairCount, out int fullPairs)
    {
        int pairs = 0;
        int full = 0;
        indent = 0;
        for (int i = 1; i < lines.Count; i++)
        {
            PdfHtmlTextLine p = lines[i - 1];
            PdfHtmlTextLine c = lines[i];
            if (Start(c) - minStart > size * 0.9 && Start(c) - minStart < size * 6 && Start(p) < Start(c) - size * 0.5 && Start(p) - minStart <= size * 0.5)
            {
                // The line went on because the next word did not fit.
                if (c.Words.Count > 0 && End(p) + (c.Words[0].Bounds.Right - c.Words[0].Bounds.Left) + size * 0.3 >= edge)
                {
                    full++;
                    pairs++;
                    indent = Start(c) - minStart;
                }
                else
                {
                    pairs++;
                }
            }
        }

        // Pairs whose first line is a full line; a block with fewer than two of them is not enough to tell a reference list from a first-line indent by itself.
        pairCount = pairs;
        fullPairs = full;
        return pairs >= 2 && full * 10 >= pairs * 7;
    }

    private List<(double Margin, double Indent)>? _pageHanging;

    /// <summary>
    /// True when another block of the page is a hanging-entry block (a reference list) with the same margin and indent: an entry of only two lines, or one split
    /// from its neighbours by the text layer, has no second pair to prove it, but the page's other entries do.
    /// </summary>
    private bool PageHangs(double margin, double indent, double size)
    {
        if (_pageHanging is null)
        {
            _pageHanging = [];
            foreach (PdfHtmlTextBlock b in _blocks)
            {
                if (b.IsTable || b.Lines.Count < 2)
                {
                    continue;
                }

                List<PdfHtmlTextLine> ls = [.. b.Lines.Where(static l => l.Words.Count > 0 && !l.IsVertical)];
                if (ls.Count < 2)
                {
                    continue;
                }

                double lo = ls.Min(Start);
                double bsize = LineProfile.Of(ls[0]).Size;
                double hi = ls.Max(End);
                double edge = hi;
                if (ls.Count >= 4)
                {
                    double[] ends = [.. ls.Select(End).Order()];
                    edge = ends[(int)(0.85 * (ends.Length - 1))];
                }

                if (IsHangingBlock(ls, bsize, lo, edge, out double ind, out int pc, out int fp) || pc >= 1 && fp == pc)
                {
                    _pageHanging.Add((lo, ind));
                }
            }
        }

        // The block itself is one of the entries counted, so three matches (the block and two more) make a list of entries.
        int matches = 0;
        foreach ((double m, double i) in _pageHanging)
        {
            if (Math.Abs(m - margin) <= size * 0.5 && Math.Abs(i - indent) <= size * 0.5)
            {
                matches++;
            }
        }

        return matches >= 3;
    }

    /// <summary>
    /// Marks the lines that belong to a stack of centred lines (see <see cref="IsCentredStack"/>). A stack is a run of lines whose centres agree, so a title
    /// block the text layer kept in one block with the paragraph under it is found as well as a block that is only centred lines.
    /// </summary>
    private static bool[] CentredStacks(List<PdfHtmlTextLine> lines, double size)
    {
        var marks = new bool[lines.Count];
        if (lines.Count < 3)
        {
            return marks;
        }

        static double Mid(PdfHtmlTextLine l) => (Start(l) + End(l)) / 2;
        int i = 0;
        while (i < lines.Count)
        {
            int j = i;
            while (j + 1 < lines.Count && lines[j].Words.Count > 0 && lines[j + 1].Words.Count > 0 && !lines[j].IsVertical && !lines[j + 1].IsVertical && Math.Abs(Mid(lines[j + 1]) - Mid(lines[j])) <= size * 0.6)
            {
                j++;
            }

            if (j - i >= 2)
            {
                List<PdfHtmlTextLine> run = lines.GetRange(i, j - i + 1);
                double lo = run.Min(Start);
                double hi = run.Max(End);
                if (IsCentredStack(run, size, lo, hi))
                {
                    for (int k = i; k <= j; k++)
                    {
                        marks[k] = true;
                    }
                }
            }

            i = j + 1;
        }

        return marks;
    }

    /// <summary>
    /// True when three or more lines are centred on one axis and one of them, not the last, stops so short that the next line's first word would have fitted:
    /// a wrapped paragraph never does, so each line is meant (a title block, an address, a dedication).
    /// </summary>
    private static bool IsCentredStack(List<PdfHtmlTextLine> lines, double size, double minStart, double maxEnd)
    {
        if (lines.Count < 3 || lines.Any(static l => l.IsVertical || l.Direction != PdfTextDirection.LeftToRight || l.Words.Count == 0))
        {
            return false;
        }

        double axis = (minStart + maxEnd) / 2;
        bool ragged = false;
        foreach (PdfHtmlTextLine l in lines)
        {
            if (Math.Abs((Start(l) + End(l)) / 2 - axis) > size * 0.6)
            {
                return false;
            }
        }

        for (int i = 0; i + 1 < lines.Count; i++)
        {
            double next = lines[i + 1].Words[0].Bounds.Right - lines[i + 1].Words[0].Bounds.Left;
            double slack = maxEnd - minStart - (End(lines[i]) - Start(lines[i]));
            if (slack > next + size * 1.2 && slack > size * 3)
            {
                ragged = true;
            }
        }

        return ragged;
    }

    private static bool ParagraphBreak(PdfHtmlTextLine p, PdfHtmlTextLine c, PdfHtmlTextLine? after, Unit unit, double typical, double size, double minStart, double maxEnd, double edge, bool hangingBlock)
    {
        double dy = p.Bounds.Top - c.Bounds.Top;
        if (p.IsVertical || c.IsVertical)
        {
            return false;
        }

        if (dy > typical * 1.55 && dy > size * 1.7)
        {
            return true;
        }

        // A first-line indent starts a paragraph, unless the previous line is indented just as far (a block indent).
        double indent = Start(c) - minStart;
        // The lines that wrap under a list marker are indented to the text (a hanging indent); they continue the item, they do not start a paragraph.
        bool hanging = unit.Marker is not null && Start(c) >= Start(unit.Lines[0]) - size * 0.3;
        // The reverse, an entry whose first line stands out and whose other lines are indented (a reference list, a glossary), is one paragraph: the line
        // after the indented one is indented as far, where a first-line indent would be followed by a line at the margin.
        bool outdentedFirst = unit.Lines.Count == 1 && Start(p) < Start(c) - size * 0.5
            && (hangingBlock || after is not null && Math.Abs(Start(after) - Start(c)) <= size * 0.5);
        // A line set in from both sides is centred under the line above it, not indented, when that line breaks off at a comma (the second line of a
        // centred list of authors); a line that closes a sentence and is followed by a centred one is a title block, each line meant.
        bool centredUnder = p.Text.TrimEnd() is { Length: > 0 } pe && pe[^1] is ',' or ';' && Math.Abs((Start(p) + End(p)) / 2 - (Start(c) + End(c)) / 2) < size * 0.5 && End(c) < End(p) - size * 1.2;
        if (!hanging && !outdentedFirst && !centredUnder && indent > size * 0.9 && indent < size * 6 && Math.Abs(Start(p) - Start(c)) > size * 0.5)
        {
            return true;
        }

        // Back at the margin after the indented lines of a hanging entry starts the next entry.
        if (unit.Marker is null && unit.Lines.Count >= 2 && Start(unit.Lines[1]) - Start(unit.Lines[0]) > size * 0.9 && Start(c) <= Start(unit.Lines[0]) + size * 0.5
            && Start(p) > Start(c) + size * 0.5)
        {
            return true;
        }

        // A raised letter or number that opens a line is the label of a note ("a Date/time is ..."): the note is a paragraph of its own.
        if (RaisedLead(c))
        {
            return true;
        }

        // A line breaks only where the next word did not fit. A line that stops short of the column by more than the next line's first word (and a gap)
        // was ended on purpose: the lines of a title block, an address or a signature are each their own paragraph.
        if (unit.Marker is null && p.Words.Count > 0 && c.Words.Count > 0 && p.Direction == c.Direction && p.Direction == PdfTextDirection.LeftToRight)
        {
            double next = c.Words[0].Bounds.Right - c.Words[0].Bounds.Left;
            double gap = edge - End(p);
            char last = p.Text.TrimEnd() is { Length: > 0 } pt ? pt[^1] : ' ';
            if (gap > next + size * 1.2 && gap > size * 3 && last is not ('-' or '‐' or '­') && !RunBuilder.IsCjkEdge(p.Text, c.Text))
            {
                return true;
            }

            // Centred lines end short on both sides: what is left of the column's width after the line is the room the next word had.
            double slack = maxEnd - minStart - (End(p) - Start(p));
            bool centred = Math.Abs((Start(p) + End(p)) / 2 - (Start(c) + End(c)) / 2) < size * 0.5 && Math.Abs(Start(p) - Start(c)) > size * 1.2;
            if (centred && slack > next + size * 1.2 && slack > size * 3 && last is not ('-' or '‐' or '­'))
            {
                return true;
            }
        }

        // A short line that closes a sentence ends its paragraph.
        if (End(p) < maxEnd - size * 2.5 && EndsTerminal(p.Text) && Math.Abs(Start(c) - Start(p)) < size * 0.6)
        {
            return unit.Lines.Count >= 1 && char.IsUpper(FirstChar(c.Text)) || char.IsDigit(FirstChar(c.Text));
        }

        return false;
    }

    /// <summary>True when a line opens with a small raised letter or number: the label of a note.</summary>
    private static bool RaisedLead(PdfHtmlTextLine l) =>
        l.Words.Count > 1 && l.Words[0].Text.Length <= 2 && l.Words[0].FontSize > 0 && l.Words[0].FontSize < l.Words[1].FontSize * 0.8 && l.Words[0].Text.All(char.IsLetterOrDigit);

    private static double TypicalPitch(List<PdfHtmlTextLine> lines, double size)
    {
        if (lines.Count < 3)
        {
            return size * 1.3;
        }

        var gaps = new List<double>(lines.Count - 1);
        for (int i = 1; i < lines.Count; i++)
        {
            double d = lines[i - 1].Bounds.Top - lines[i].Bounds.Top;
            if (d > 0)
            {
                gaps.Add(d);
            }
        }

        if (gaps.Count == 0)
        {
            return size * 1.3;
        }

        gaps.Sort();
        return gaps[gaps.Count / 2];
    }

    private SNode MakeParagraph(List<PdfHtmlTextLine> lines, double size)
    {
        bool mono = Body > 0 && _p.Context.Options.FontMapping == PdfHtmlFontMapping.Generic && _p.Stats.Family != "mono"
            && lines.All(l => l.Words.Count > 0 && l.Words.All(w => w.FontName is not null && FontStyle.Family(w.FontName) == "mono"));
        if (mono)
        {
            var pre = new SNode("pre");
            var sb = new System.Text.StringBuilder();
            foreach (PdfHtmlTextLine l in lines)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(RunBuilder.StripSoftHyphens(string.Join(' ', l.Words.Select(static w => w.Text))));
            }

            pre.Runs = [new SRun { Text = sb.ToString(), Kind = RunKind.Code }];
            return pre;
        }

        var p = new SNode("p");
        FillRuns(p, lines, bold: false);
        SetDir(p, lines);
        p.Size = size;
        p.Left = lines.Min(Start);
        p.Right = lines.Max(End);
        p.OpenEnd = p.Runs is { Count: > 0 } r && !EndsTerminal(RunBuilder.PlainText(r));
        PdfHtmlTextLine last = lines[^1];
        p.FullEnd = End(last) >= p.Right - size * 1.5 && lines.Count >= 1;
        string firstText = lines[0].Text;
        p.OpenStart = Start(lines[0]) - p.Left < size * 0.9;
        p.LowerStart = firstText.Length > 0 && char.IsLower(FirstChar(firstText)) && !RaisedLead(lines[0]);
        p.StartsUpper = firstText.Length > 0 && (char.IsUpper(FirstChar(firstText)) || char.IsDigit(FirstChar(firstText)));
        return p;
    }

    private static char FirstChar(string s) => s.Length > 0 ? s[0] : ' ';

    private static bool EndsTerminal(string text)
    {
        string t = text.TrimEnd();
        return t.Length == 0 || TerminalPunctuation.Contains(t[^1], StringComparison.Ordinal);
    }

    private static double Start(PdfHtmlTextLine l) => l.Direction == PdfTextDirection.RightToLeft ? -l.Bounds.Right : l.Bounds.Left;

    private static double End(PdfHtmlTextLine l) => l.Direction == PdfTextDirection.RightToLeft ? -l.Bounds.Left : l.Bounds.Right;

    private static void SetDir(SNode n, List<PdfHtmlTextLine> lines)
    {
        int rtl = lines.Count(static l => l.Direction == PdfTextDirection.RightToLeft);
        if (rtl * 2 > lines.Count)
        {
            n.Set("dir", "rtl");
        }
    }

    // ------------------------------------------------------------------ runs

    /// <summary>Fills a node's runs from lines of words. A paragraph set wholly in bold or wholly in italic is not marked up: its style is the paragraph's own.</summary>
    private void FillRuns(SNode node, IReadOnlyList<PdfHtmlTextLine> lines, bool bold, bool stripBold = false)
    {
        _ = bold;
        var runs = new List<SRun>();
        var rb = new RunBuilder(runs, _p.Stats.Vocabulary);
        foreach (PdfHtmlTextLine line in lines)
        {
            int id = _p.NextLine();
            double lineSize = LineProfile.Of(line).Size;
            foreach (PdfHtmlTextWord w in line.Words)
            {
                RunStyle s = _p.StyleOf(w, line, lineSize);
                rb.Add(w, id, stripBold ? s with { Bold = false } : s);
            }
        }

        ClearUniformStyle(runs);
        node.Runs = runs;
    }

    private static void ClearUniformStyle(List<SRun> runs)
    {
        if (runs.Count == 0)
        {
            return;
        }

        bool allBold = true;
        bool allItalic = true;
        foreach (SRun r in runs)
        {
            allBold &= r.Bold;
            allItalic &= r.Italic;
        }

        if (allBold || allItalic)
        {
            foreach (SRun r in runs)
            {
                if (allBold)
                {
                    r.Bold = false;
                }

                if (allItalic)
                {
                    r.Italic = false;
                }
            }

            MergeRuns(runs);
        }
    }

    private static void MergeRuns(List<SRun> runs)
    {
        for (int i = runs.Count - 1; i > 0; i--)
        {
            if (runs[i - 1].SameStyle(runs[i]))
            {
                runs[i - 1].Text += runs[i].SpaceBefore ? " " + runs[i].Text : runs[i].Text;
                runs.RemoveAt(i);
            }
        }
    }

    // ------------------------------------------------------------------ list markers

    private static bool IsBulletChar(char c) => Bullets.Contains(c, StringComparison.Ordinal);

    private HashSet<(char Char, int Left)>? _puaMarkers;

    // Arrows that slides and handouts use as list bullets. Unlike the discs they are also ordinary symbols (a maths arrow), so they are bullets only where
    // the page repeats them at one left edge, as the private-use bullets are.
    private const string ArrowBullets = "→➔➜➝➡⇒▶▷";

    private static bool IsPageBulletCandidate(char c) => c is >= '' and <= '' || ArrowBullets.Contains(c, StringComparison.Ordinal);

    /// <summary>
    /// A lone private-use character that opens at least two lines of the page at one left edge: symbol fonts such as OpenSymbol and Wingdings draw their list
    /// discs there and the text layer has no other name for them. One such character on its own may be a math symbol, so a single line is not enough.
    /// </summary>
    private bool IsPageBullet(char c, double left)
    {
        if (!IsPageBulletCandidate(c))
        {
            return false;
        }

        if (_puaMarkers is null)
        {
            var counts = new Dictionary<(char, int), int>();
            foreach (PdfHtmlTextBlock b in _blocks)
            {
                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    if (!l.IsVertical && l.Words.Count > 1 && l.Words[0].Text is { Length: 1 } t && IsPageBulletCandidate(t[0]))
                    {
                        var key = (t[0], (int)Math.Round(l.Words[0].Bounds.Left / 3));
                        counts[key] = counts.GetValueOrDefault(key) + 1;
                    }
                }
            }

            _puaMarkers = [.. counts.Where(static kv => kv.Value >= 2).Select(static kv => kv.Key)];
        }

        int slot = (int)Math.Round(left / 3);
        return _puaMarkers.Contains((c, slot)) || _puaMarkers.Contains((c, slot - 1)) || _puaMarkers.Contains((c, slot + 1));
    }

    private static readonly string Bullets = "\u2022\u00B7\u25AA\u25A0\u25CF\u25CB\u25E6\u2023\u27A2\u27A4\u25BA\u2043\u25AB\u25A1\u2756\u2713\u2714\u29BF\u25C6\u25C7\u2219\uF0B7\uF0A7\uF0D8";

    private bool StartsWithMarker(PdfHtmlTextLine line, out Marker? marker)
    {
        marker = null;
        if (line.Words.Count == 0 || line.IsVertical)
        {
            return false;
        }

        PdfHtmlTextWord w0 = line.Words[0];
        string t = w0.Text;
        if (t.Length == 0)
        {
            return false;
        }

        // A bullet the page draws as a small filled shape (a browser's list disc) has no glyph to find.
        if (TryVectorBullet(line, out double bulletLeft))
        {
            marker = new Marker(false, '*', 0, 0, bulletLeft, string.Empty);
            return true;
        }

        // A bullet is a lone symbol, or a strong bullet glued to the text.
        if (t.Length == 1 && (IsBulletChar(t[0]) || IsPageBullet(t[0], w0.Bounds.Left) || t[0] is '-' or '\u2013' or '\u2014' or '*' or '\u2212') && line.Words.Count > 1)
        {
            marker = new Marker(false, '*', 0, 1, w0.Bounds.Left, t);
            return true;
        }

        if (t.Length > 1 && IsBulletChar(t[0]))
        {
            marker = new Marker(false, '*', 0, 0, w0.Bounds.Left, t[..1]);
            return true;
        }

        if (line.Words.Count < 2 || t.Length > 8)
        {
            return false;
        }

        string core = t;
        bool paren = false;
        if (core.Length >= 3 && core[0] == '(' && core[^1] == ')')
        {
            core = core[1..^1];
            paren = true;
        }
        else if (core.Length >= 2 && core[^1] is '.' or ')')
        {
            core = core[..^1];
        }
        else
        {
            return false;
        }

        _ = paren;
        if (core.Length is >= 1 and <= 3 && core.All(char.IsAsciiDigit) && int.TryParse(core, NumberStyles.None, CultureInfo.InvariantCulture, out int num) && num <= 999)
        {
            marker = new Marker(true, '1', num, 1, w0.Bounds.Left, t);
            return true;
        }

        if (core.Length == 1 && char.IsAsciiLetter(core[0]))
        {
            char c = core[0];
            bool upper = char.IsAsciiLetterUpper(c);
            if (core is "i" or "v" or "x" or "I" or "V" or "X")
            {
                marker = new Marker(true, upper ? 'I' : 'i', Roman(core), 1, w0.Bounds.Left, t);
                return true;
            }

            marker = new Marker(true, upper ? 'A' : 'a', char.ToLowerInvariant(c) - 'a' + 1, 1, w0.Bounds.Left, t);
            return true;
        }

        int rv = Roman(core);
        if (rv > 0 && core.Length <= 6 && (core.All(static ch => ch is 'i' or 'v' or 'x') || core.All(static ch => ch is 'I' or 'V' or 'X')))
        {
            marker = new Marker(true, char.IsAsciiLetterUpper(core[0]) ? 'I' : 'i', rv, 1, w0.Bounds.Left, t);
            return true;
        }

        return false;
    }

    private static int Roman(string s)
    {
        int total = 0;
        int prev = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            int v = char.ToLowerInvariant(s[i]) switch { 'i' => 1, 'v' => 5, 'x' => 10, _ => 0 };
            if (v == 0)
            {
                return 0;
            }

            total += v < prev ? -v : v;
            prev = Math.Max(prev, v);
        }

        return total;
    }

    // ------------------------------------------------------------------ notes

    private bool IsNote(PdfHtmlTextBlock block, List<PdfHtmlTextLine> lines, double size)
    {
        if (block.IsTable || lines.Count > 10 || size > Body * 0.93 || size < Body * 0.6 || !_p.Stats.Measured)
        {
            return false;
        }

        string text = string.Join(' ', lines.Select(static l => l.Text));
        if (CaptionLike(text))
        {
            return false;
        }

        // A note is small print that stands apart: marked, or at the foot below everything set in body size, or - in a document that has almost no
        // small print, so this cannot be a style of the text - a short block of it anywhere.
        if (!LooksLikeProse(text))
        {
            return false;
        }

        bool marker = NoteMarker(lines[0], out _);
        // Slides are set in sizes of their own: a line a little smaller than the rest of a slide is a takeaway or a source line, not small print under a text.
        if (!marker && IsSlidePage())
        {
            return false;
        }

        bool below = block.Bounds.Top <= LowestBodyBottom() + Body * 0.5;
        if (marker)
        {
            return below && block.Bounds.Top < _p.Analysis.Height * 0.5;
        }

        return below && block.Bounds.Top < _p.Analysis.Height * 0.25 && _p.Stats.SmallShare < 0.3 || lines.Count <= 2 && _p.Stats.SmallShare < 0.2;
    }

    /// <summary>Several words, mostly letters: a sentence of small print, not a table row, a formula or a citation number.</summary>
    private static bool LooksLikeProse(string text)
    {
        int words = 0;
        int letters = 0;
        int chars = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
                continue;
            }

            chars++;
            letters += char.IsLetter(c) ? 1 : 0;
            if (!inWord)
            {
                words++;
                inWord = true;
            }
        }

        // Fragments of a formula (exponents, subscripts: "β ϒ β+ϒ") are letters too, but words run longer than two characters.
        return words >= 4 && letters * 10 >= chars * 7 && chars * 2 >= words * 5;
    }

    private double? _lowestBody;

    /// <summary>The lowest edge of any line set in body size on the page (the page's top when it has none).</summary>
    private double LowestBodyBottom()
    {
        if (_lowestBody is { } v)
        {
            return v;
        }

        double low = double.MaxValue;
        foreach (PdfHtmlTextBlock b in _p.Analysis.Text.Blocks)
        {
            if (b.Role != PdfTextRole.Body)
            {
                continue;
            }

            foreach (PdfHtmlTextLine l in b.Lines)
            {
                LineProfile pr = LineProfile.Of(l);
                if (pr.Chars >= 20 && pr.Size > Body * 0.93)
                {
                    low = Math.Min(low, l.Bounds.Bottom);
                }
            }
        }

        _lowestBody = low == double.MaxValue ? _p.Analysis.Height : low;
        return _lowestBody.Value;
    }

    private static readonly string[] CaptionWords =
    [
        "figure", "fig.", "fig ", "table", "chart", "photo", "image", "illustration", "plate", "diagram", "map", "source", "abb.", "abbildung", "tabelle", "figura", "tabla", "tableau", "\u56FE", "\u8868", "\u56F3",
    ];

    internal static bool CaptionLike(string text)
    {
        string t = text.TrimStart();
        foreach (string w in CaptionWords)
        {
            if (t.StartsWith(w, StringComparison.OrdinalIgnoreCase))
            {
                string rest = t[w.Length..].TrimStart();
                if (rest.Length > 0 && (char.IsDigit(rest[0]) || w is "source" or "map") && (w != "source" || rest.StartsWith(':') || rest.StartsWith('.')))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool NoteMarker(PdfHtmlTextLine line, out string marker)
    {
        marker = string.Empty;
        if (line.Words.Count < 2)
        {
            return false;
        }

        string t = line.Words[0].Text;
        string core = t.Trim('[', ']', '(', ')', '.', ':');
        if (core.Length is >= 1 and <= 3 && (core.All(char.IsAsciiDigit) || core.All(static c => c is '*' or '\u2020' or '\u2021' or '\u00A7' or '\u00B6' or '#')))
        {
            marker = core;
            return true;
        }

        return false;
    }

    private void AddNote(List<PdfHtmlTextLine> lines, double size)
    {
        string marker = string.Empty;
        bool hasMarker = NoteMarker(lines[0], out marker);
        var note = new SNode("aside");
        string id = _p.NextNoteId(out string refId);
        note.Set("id", id);
        note.Set("role", "doc-footnote");
        var body = new SNode("p");
        if (hasMarker)
        {
            // The marker is the label of the note; the text after it is the note.
            var runs = new List<SRun>();
            var rb = new RunBuilder(runs, _p.Stats.Vocabulary);
            for (int li = 0; li < lines.Count; li++)
            {
                PdfHtmlTextLine line = lines[li];
                int lid = _p.NextLine();
                double ls = LineProfile.Of(line).Size;
                for (int wi = 0; wi < line.Words.Count; wi++)
                {
                    if (li == 0 && wi == 0)
                    {
                        continue;
                    }

                    rb.Add(line.Words[wi], lid, _p.StyleOf(line.Words[wi], line, ls));
                }
            }

            ClearUniformStyle(runs);
            body.Runs = runs;
        }
        else
        {
            FillRuns(body, lines, bold: false);
        }

        if (body.Runs is not { Count: > 0 })
        {
            return;
        }

        SetDir(body, lines);
        note.Kids.Add(body);
        note.Size = size;
        _notes.Add((note, hasMarker ? marker : string.Empty, id, refId));
        FlowAdd(note, lines);
    }

    /// <summary>Links each note that has a marker to the first matching superscript in the page's text, and back.</summary>
    private void LinkNotes()
    {
        foreach ((SNode note, string marker, string id, string refId) in _notes)
        {
            if (marker.Length == 0)
            {
                continue;
            }

            SRun? found = null;
            foreach (Flow f in _flow)
            {
                if (f.Node == note || f.Node.Tag is "aside")
                {
                    continue;
                }

                found = FindSuperscript(f.Node, marker);
                if (found is not null)
                {
                    break;
                }
            }

            if (found is null)
            {
                continue;
            }

            found.NoteTarget = id;
            found.NoteSourceId = refId;
            var back = new SNode("a");
            back.Set("href", "#" + refId).Set("role", "doc-backlink").Set("class", "backlink").Set("aria-label", "Back to text");
            note.Kids.Add(back);
        }
    }

    private static SRun? FindSuperscript(SNode root, string marker)
    {
        var stack = new Stack<SNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            SNode n = stack.Pop();
            if (n.Runs is not null)
            {
                foreach (SRun r in n.Runs)
                {
                    if (r.Kind == RunKind.Superscript && r.NoteTarget is null && r.Text == marker)
                    {
                        return r;
                    }
                }
            }

            for (int i = n.Kids.Count - 1; i >= 0; i--)
            {
                stack.Push(n.Kids[i]);
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ flow

    private void FlowAdd(SNode node, List<PdfHtmlTextLine> lines)
    {
        double l = double.MaxValue;
        double b = double.MaxValue;
        double r = double.MinValue;
        double t = double.MinValue;
        foreach (PdfHtmlTextLine line in lines)
        {
            l = Math.Min(l, line.Bounds.Left);
            r = Math.Max(r, line.Bounds.Right);
            b = Math.Min(b, line.Bounds.Bottom);
            t = Math.Max(t, line.Bounds.Top);
        }

        node.Order = _currentOrder;
        _flow.Add(new Flow(node, new PdfRectangle(l, b, r, t)) { Turn = lines.Count > 0 && lines[0].Words.Count > 0 ? lines[0].Words[0].Turn & 3 : 0 });
    }

    private void FlowAdd(SNode node, PdfRectangle bounds)
    {
        node.Order = _currentOrder;
        _flow.Add(new Flow(node, bounds));
    }
}
