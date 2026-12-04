using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>A drawing made of paths found on a page with no structure: where it is, and the text lines that stand inside it.</summary>
internal sealed class FigureRegion(PdfRectangle bounds)
{
    internal PdfRectangle Bounds { get; set; } = bounds;

    internal int Shapes { get; set; }

    internal int Rects { get; set; }

    internal List<PdfHtmlTextLine> Lines { get; } = [];

    internal SNode? Node { get; set; }
}

// Vector figures of a page without a structure tree: the drawing is cut from the page picture, and its labels stay in the page as text that is part of the
// figure (not paragraphs of their own), so the reading flow is not broken by axis numbers and legend entries while the text still copies and searches.
internal sealed partial class UntaggedBuilder
{
    // Paths closer than this (points) are parts of one drawing.
    private const double JoinGap = 6;

    // A drawing is at least this big (points); smaller marks are decoration (bullets, underlines, small icons).
    private const double MinFigureWidth = 50;
    private const double MinFigureHeight = 36;

    // Curves or slanted segments at least this many make a drawing (a line chart, a map, a diagram); bars need four boxes of different sizes besides.
    private const int MinShapes = 6;
    private const int MinBars = 4;

    /// <summary>
    /// Finds the drawings on the page: groups of paths that touch (within <see cref="JoinGap"/>), joined by the hairlines that run into them (axes, grid, leaders),
    /// of a size and make that is a chart or a diagram rather than a table, a box round prose or a rule.
    /// </summary>
    private List<FigureRegion> FindFigures()
    {
        var result = new List<FigureRegion>();
        List<VectorMark> marks = _objects.Marks;
        if (marks.Count < MinShapes)
        {
            return result;
        }

        PdfHtmlPageAnalysis a = _p.Analysis;
        double pageArea = a.Width * a.Height;
        var ink = new List<VectorMark>();
        var rules = new List<VectorMark>();
        foreach (VectorMark m in marks)
        {
            double w = m.Bounds.Right - m.Bounds.Left;
            double h = m.Bounds.Top - m.Bounds.Bottom;
            if (w * h >= pageArea * 0.5 || w >= a.Width * 0.95 && h >= a.Height * 0.5)
            {
                // A page background or frame.
                continue;
            }

            (m.Kind == MarkKind.Rule ? rules : ink).Add(m);
        }

        if (ink.Count < MinShapes)
        {
            return result;
        }

        // Touching marks form one group (union-find over a sweep along x; the page's mark count is bounded).
        ink.Sort(static (x, y) => x.Bounds.Left.CompareTo(y.Bounds.Left));
        int[] parent = new int[ink.Count];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        long budget = 20_000_000;
        for (int i = 0; i < ink.Count && budget > 0; i++)
        {
            PdfRectangle bi = ink[i].Bounds;
            for (int j = i + 1; j < ink.Count; j++)
            {
                PdfRectangle bj = ink[j].Bounds;
                if (bj.Left > bi.Right + JoinGap)
                {
                    break;
                }

                budget--;
                if (bj.Bottom <= bi.Top + JoinGap && bj.Top >= bi.Bottom - JoinGap)
                {
                    parent[Find(j)] = Find(i);
                }
            }
        }

        var groups = new Dictionary<int, FigureRegion>();
        var rectsOf = new Dictionary<int, List<PdfRectangle>>();
        for (int i = 0; i < ink.Count; i++)
        {
            int r = Find(i);
            PdfRectangle b = ink[i].Bounds;
            if (!groups.TryGetValue(r, out FigureRegion? g))
            {
                groups[r] = g = new FigureRegion(b);
                rectsOf[r] = [];
            }

            g.Bounds = Union(g.Bounds, b);
            if (ink[i].Kind == MarkKind.Shape)
            {
                g.Shapes++;
            }
            else
            {
                g.Rects++;
                rectsOf[r].Add(b);
            }
        }

        foreach ((int root, FigureRegion g) in groups.OrderBy(static kv => kv.Value.Bounds.Left).ThenBy(static kv => kv.Value.Bounds.Bottom))
        {
            if (g.Shapes >= MinShapes || HasBars(rectsOf[root]))
            {
                result.Add(g);
            }
        }

        // The hairlines that touch a drawing (axes, grid, leader lines) belong to it and may make it bigger.
        foreach (FigureRegion g in result)
        {
            PdfRectangle grown = g.Bounds;
            foreach (VectorMark r in rules)
            {
                PdfRectangle b = r.Bounds;
                if (b.Left <= g.Bounds.Right + JoinGap && b.Right >= g.Bounds.Left - JoinGap && b.Bottom <= g.Bounds.Top + JoinGap && b.Top >= g.Bounds.Bottom - JoinGap
                    && b.Right - b.Left < a.Width * 0.9 && b.Top - b.Bottom < a.Height * 0.9)
                {
                    grown = Union(grown, b);
                }
            }

            g.Bounds = grown;
        }

        // A chart's axis numbers, titles and legend stand just outside its lines: short labels near a drawing are part of it, and a label brings the next one
        // in (an axis title lies beyond the tick numbers). Captions and running text are not labels.
        List<PdfHtmlTextLine> candidates = [.. a.Text.Blocks.Where(b => !b.IsTable && !IsFurnitureBlock(b)).SelectMany(static b => b.Lines)
            .Where(static l => !l.IsVertical && l.Words.Count is >= 1 and <= 6 && l.Text.Length <= 32 && !CaptionLike(l.Text) && !(l.Words.Count >= 3 && EndsTerminal(l.Text)))];
        foreach (FigureRegion g in result)
        {
            for (int round = 0; round < 4; round++)
            {
                bool grew = false;
                foreach (PdfHtmlTextLine l in candidates)
                {
                    double height = l.Bounds.Top - l.Bounds.Bottom;
                    double margin = Math.Max(8, height * 1.2);
                    if (height > 0 && height < 40 && !Inside(l.Bounds, g.Bounds) && Overlaps(l.Bounds, g.Bounds, margin))
                    {
                        PdfRectangle u = Union(g.Bounds, l.Bounds);
                        if (u.Right - u.Left <= a.Width * 0.95 && u.Top - u.Bottom <= a.Height * 0.7)
                        {
                            g.Bounds = u;
                            grew = true;
                        }
                    }
                }

                if (!grew)
                {
                    break;
                }
            }
        }

        // Drawings that overlap are one.
        for (int i = 0; i < result.Count; i++)
        {
            for (int j = result.Count - 1; j > i; j--)
            {
                if (Overlaps(result[i].Bounds, result[j].Bounds, 0))
                {
                    result[i].Bounds = Union(result[i].Bounds, result[j].Bounds);
                    result[i].Shapes += result[j].Shapes;
                    result[i].Rects += result[j].Rects;
                    result.RemoveAt(j);
                }
            }
        }

        // A table's own rules and fills are not a figure; a box round running text is not either.
        var kept = new List<FigureRegion>();
        foreach (FigureRegion g in result)
        {
            double w = g.Bounds.Right - g.Bounds.Left;
            double h = g.Bounds.Top - g.Bounds.Bottom;
            if (w < MinFigureWidth || h < MinFigureHeight || w * h > pageArea * 0.7)
            {
                continue;
            }

            if (a.Tables.Any(t => Overlap(t.Bounds, g.Bounds) > 0.3 * Area(t.Bounds)))
            {
                continue;
            }

            int prose = 0;
            foreach (PdfHtmlTextBlock block in a.Text.Blocks)
            {
                // Running heads, feet and page numbers are written once, as page furniture; a drawing that happens to reach them does not carry them too.
                if (IsFurnitureBlock(block))
                {
                    continue;
                }

                foreach (PdfHtmlTextLine line in block.Lines)
                {
                    if (Inside(line.Bounds, g.Bounds))
                    {
                        g.Lines.Add(line);
                        // Running text (long lines, or lines of several words that end like a sentence) means a boxed passage or a form, not a drawing's labels.
                        if (line.Text.Length >= 50 || line.Words.Count >= 5 && EndsTerminal(line.Text))
                        {
                            prose++;
                        }
                    }
                }
            }

            if (prose >= 2)
            {
                g.Lines.Clear();
                continue;
            }

            kept.Add(g);
        }

        return kept;
    }

    /// <summary>True for a block the page flow writes as a running head or foot: the text layer says so, or the document's furniture keys do.</summary>
    private bool IsFurnitureBlock(PdfHtmlTextBlock block)
    {
        if (block.Role is PdfTextRole.Header or PdfTextRole.Footer)
        {
            return true;
        }

        PdfHtmlPageAnalysis a = _p.Analysis;
        PdfRectangle page = new(0, 0, a.Width, a.Height);
        return block.Role == PdfTextRole.Body && block.Lines.Count > 0
            && TextStats.FurnitureKey(block, page, _p.Context.Document.Document.Pages[a.PageIndex].Rotate % 180 != 0) is { } key && _p.Stats.Furniture.Contains(key);
    }

    /// <summary>
    /// Bars of a bar chart: at least <see cref="MinBars"/> boxes that stand on one line (or start at one line) and differ in how far they reach. A table's cell
    /// fills have equal heights along a row and share both edges, so they are not bars.
    /// </summary>
    private static bool HasBars(List<PdfRectangle> rects)
    {
        if (rects.Count < MinBars)
        {
            return false;
        }

        foreach (bool vertical in new[] { true, false })
        {
            var byBase = new Dictionary<int, HashSet<int>>();
            var count = new Dictionary<int, int>();
            foreach (PdfRectangle r in rects)
            {
                int edge = (int)Math.Round(vertical ? r.Bottom : r.Left);
                int extent = (int)Math.Round(vertical ? r.Top - r.Bottom : r.Right - r.Left);
                if (!byBase.TryGetValue(edge, out HashSet<int>? set))
                {
                    byBase[edge] = set = [];
                    count[edge] = 0;
                }

                set.Add(extent / 2);
                count[edge]++;
            }

            foreach ((int edge, HashSet<int> extents) in byBase)
            {
                if (count[edge] >= MinBars && extents.Count >= 3)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static double Area(PdfRectangle r) => Math.Max(0, r.Right - r.Left) * Math.Max(0, r.Top - r.Bottom);

    private static double Overlap(PdfRectangle a, PdfRectangle b)
    {
        double w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        double h = Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom);
        return w > 0 && h > 0 ? w * h : 0;
    }

    private static bool Overlaps(PdfRectangle a, PdfRectangle b, double gap) =>
        a.Left <= b.Right + gap && a.Right >= b.Left - gap && a.Bottom <= b.Top + gap && a.Top >= b.Bottom - gap;

    /// <summary>True when most of a line lies inside <paramref name="area"/>.</summary>
    private static bool Inside(PdfRectangle line, PdfRectangle area)
    {
        double la = Area(line);
        return la > 0 && Overlap(line, area) >= la * 0.8;
    }

    /// <summary>
    /// Cuts the found drawings from the page picture. A drawing that cannot be cut (no picture, a limit) is left to the text pass, so nothing is lost; a cut
    /// one takes the lines inside it out of the text flow and carries them as its labels.
    /// </summary>
    private void CutFigures()
    {
        List<FigureRegion> found = FindFigures();
        foreach (FigureRegion g in found)
        {
            _p.Context.CancellationToken.ThrowIfCancellationRequested();
            SNode? img = _p.CutRegion(g.Bounds, string.Empty);
            if (img is null)
            {
                continue;
            }

            var fig = new SNode("figure");
            fig.Kids.Add(img);
            if (g.Lines.Count > 0)
            {
                // The labels keep their reading order inside the drawing: top to bottom, then left to right.
                IEnumerable<PdfHtmlTextLine> ordered = g.Lines.OrderByDescending(static l => Math.Round(l.Bounds.Top)).ThenBy(static l => l.Bounds.Left);
                var labels = new SNode("span");
                labels.Set("class", "figure-text");
                labels.Runs = [];
                var rb = new RunBuilder(labels.Runs, _p.Stats.Vocabulary);
                var plain = new RunStyle(false, false, RunKind.Normal, null, null, null);
                foreach (PdfHtmlTextLine line in ordered)
                {
                    int id = _p.NextLine();
                    foreach (PdfHtmlTextWord w in line.Words)
                    {
                        rb.Add(w, id, in plain);
                    }

                    _figureLines.Add(line);
                }

                fig.Kids.Add(labels);
            }

            g.Node = fig;
            _figures.Add(g);
        }
    }

    private readonly List<FigureRegion> _figures = [];
    private readonly HashSet<PdfHtmlTextLine> _figureLines = new(ReferenceEqualityComparer.Instance);
}
