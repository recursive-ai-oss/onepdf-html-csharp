using System.Globalization;
using OnePdf.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// Reflowing output: headings, paragraphs, lists, tables, figures and notes in reading order, in plain semantic HTML. A tagged file's structure tree
/// decides the elements; any other page is read from its layout. A paragraph, list or table that a page break cuts is written once.
/// </summary>
internal sealed class SemanticEmitter : PageEmitter
{
    internal override string BodyClass => "onepdf-semantic";

    internal override bool WrapInMain => true;

    internal override string Css => CssWith("system-ui,sans-serif");

    internal override string CssFor(DocumentContext document)
    {
        if (document.Options.FontMapping == PdfHtmlFontMapping.None)
        {
            return Css;
        }

        return CssWith(document.Facts.Stats.Family switch
        {
            "serif" => "Georgia,'Times New Roman',serif",
            "mono" => "ui-monospace,Menlo,Consolas,monospace",
            _ => "system-ui,sans-serif",
        });
    }

    internal override SemanticFaces? PrepareDocument(DocumentContext document, IPdfHtmlSink sink, int degree, List<PdfHtmlAsset> files, CancellationToken cancellationToken) =>
        document.Options.Fonts == PdfHtmlFontMode.WebFonts ? SemanticFaces.ForDocument(document, sink, degree, files, cancellationToken) : null;

    internal override string CssFor(DocumentContext document, SemanticFaces? faces) => CssFor(document) + (faces?.Css ?? string.Empty);

    private static string CssWith(string family) =>
        "body{font-family:" + family + ";line-height:1.5;max-width:50rem;margin:0 auto;padding:1rem}" +
        "img{max-width:100%;height:auto}figure{margin:1em 0}figcaption,caption{font-size:.9em;color:#444}" +
        ".page{border-bottom:1px solid #ccc;margin-bottom:2rem;padding-bottom:1rem}.page-marker{display:block;height:0}" +
        "p{margin:.5em 0}.header,.footer{color:#555;font-size:.85em}pre{white-space:pre-wrap}" +
        "table{border-collapse:collapse}td,th{border:1px solid #bbb;padding:.2em .5em;text-align:left}" +
        ".annotation{border-left:3px solid #ccc;padding-left:.75em;color:#444;font-size:.9em}" +
        "aside[role=doc-footnote]{font-size:.85em;margin:1em 0}.backlink::before{content:\"\\21A9\"}" +
        ".figure-text{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0);white-space:nowrap}" +
        ".ff-serif{font-family:Georgia,'Times New Roman',serif}.ff-sans{font-family:system-ui,Arial,sans-serif}";

    internal override bool JoinsPages => true;

    internal override object Prepare(EmitContext c)
    {
        DocumentContext doc = c.Document;
        PdfHtmlPageAnalysis a = c.Analysis;
        TextStats stats = doc.Facts.Stats;
        if (!stats.Measured)
        {
            stats = TextStats.OfPage(a.Text);
        }

        var pc = new SemanticPageContext(c, stats);
        if (c.Options.Fonts == PdfHtmlFontMode.WebFonts)
        {
            // A document converted as a whole has its fonts in the document style; a page converted on its own carries its own.
            pc.Faces = c.DocumentFaces ?? SemanticFaces.Build(c);
        }

        PageObjects objects = PageObjects.For(doc, a);
        TagIndex? tags = doc.Facts.Tags;
        SPage page = tags is not null && TaggedBuilder.Coverage(a, tags) > 0 ? Mix(pc, objects, tags) : new UntaggedBuilder(pc, objects).Build();
        page.FontCss = c.DocumentFaces is null ? pc.Faces?.Css ?? string.Empty : string.Empty;
        return page;
    }

    /// <summary>
    /// A page the tree covers in part: the tree decides what it covers, the layout is read for the text it leaves out, and that text is put among the
    /// tagged elements by where it stands in the page's reading order (an element goes before the first tagged element that starts later).
    /// </summary>
    private static SPage Mix(SemanticPageContext pc, PageObjects objects, TagIndex tags)
    {
        PdfHtmlPageAnalysis a = pc.Analysis;
        List<PdfHtmlTextBlock> rest = TaggedBuilder.Leftover(a, tags, objects, out List<int> orders);
        pc.DeferLinkReport = rest.Count > 0;
        SPage page = TaggedBuilder.Build(pc, objects, tags);
        if (rest.Count == 0)
        {
            return page;
        }

        SPage extra = new UntaggedBuilder(pc, objects, rest, orders).Build();
        pc.DeferLinkReport = false;
        pc.ReportUnplacedLinks();
        page.Header.AddRange(extra.Header);
        page.Footer.AddRange(extra.Footer);
        page.Asides.AddRange(extra.Asides);

        // The document element (and any wrapper that writes no element of its own) holds the whole tagged part as one block: put the text the tree
        // left out between its children, and keep the wrapper itself, whose key joins it to the next page's.
        List<SNode> tagged = page.Blocks;
        while (tagged.Count == 1 && tagged[0].Tag.Length == 0 && tagged[0].Runs is not { Count: > 0 } && tagged[0].Kids.Count > 0)
        {
            tagged = tagged[0].Kids;
        }

        foreach (SNode n in extra.Blocks)
        {
            Place(tagged, n);
        }

        return page;
    }

    /// <summary>
    /// Puts an inferred block among tagged siblings by its place in the page's reading order: after the last element that starts no later, and inside that
    /// element when it is a container (a section, a division, a list) whose text runs past the block, so a sentence the tree left out of a section stays in it.
    /// Elements with no text of their own (a figure) take the order of the element before them.
    /// </summary>
    private static void Place(List<SNode> list, SNode n)
    {
        for (int depth = 0; depth < 64; depth++)
        {
            int at = 0;
            int last = 0;
            int hold = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Order >= 0)
                {
                    last = list[i].Order;
                }

                if (last <= n.Order)
                {
                    at = i + 1;
                    hold = i;
                }
            }

            if (hold >= 0 && list[hold] is { Kids.Count: > 0 } c && c.Runs is not { Count: > 0 } && c.Tag is not ("figure" or "table" or "ul" or "ol")
                && (list.Count == 1 || MaxOrder(c) >= n.Order))
            {
                list = c.Kids;
                continue;
            }

            list.Insert(at, n);
            return;
        }

        list.Add(n);
    }

    /// <summary>The highest reading-order index among a node and its descendants, or -1.</summary>
    private static int MaxOrder(SNode root)
    {
        int max = -1;
        var stack = new Stack<SNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            SNode x = stack.Pop();
            max = Math.Max(max, x.Order);
            foreach (SNode k in x.Kids)
            {
                stack.Push(k);
            }
        }

        return max;
    }

    internal override bool IsEmpty(object model) => model is SPage { Blocks.Count: 0 };

    internal override void Join(object previous, object next)
    {
        SPage a = (SPage)previous;
        SPage b = (SPage)next;
        PageJoiner.Join(a, b);
    }

    internal override MutableNode Render(EmitContext c, object model)
    {
        var page = (SPage)model;
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
        string n = (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        MutableNode root;
        if (c.Options.PageBoundaries == PdfHtmlPageBoundaries.Section)
        {
            root = b.Element("section", ("id", "page-" + n), ("class", "page"), ("data-page", n));
        }
        else
        {
            root = b.Document.CreateDocumentFragment();
            string label = c.Document.Document.PageLabels?.GetLabel(a.PageIndex) is { Length: > 0 and <= 64 } l ? l : n;
            b.Add(root, "span", ("id", "page-" + n), ("class", "page-marker"), ("role", "doc-pagebreak"), ("aria-label", "Page " + label));
        }

        if (page.FontCss.Length > 0)
        {
            b.AddText(b.Add(root, "style"), page.FontCss);
        }

        SemanticRenderer.Render(b, root, page.Header);
        SemanticRenderer.Render(b, root, page.Blocks);
        SemanticRenderer.Render(b, root, page.Footer);
        return root;
    }

    internal override MutableNode Emit(EmitContext context) => Render(context, Prepare(context));

    internal static int FindLink(IReadOnlyList<PdfHtmlLink> links, PdfRectangle word)
    {
        double cx = (word.Left + word.Right) / 2;
        double cy = (word.Bottom + word.Top) / 2;
        for (int i = 0; i < links.Count; i++)
        {
            PdfRectangle r = links[i].Bounds;
            if (cx >= r.Left && cx <= r.Right && cy >= r.Bottom && cy <= r.Top)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>Joins the end of one page's model to the start of the next page's: what a page break cut in two is written once.</summary>
internal static class PageJoiner
{
    internal static void Join(SPage a, SPage b)
    {
        if (a.Blocks.Count == 0 || b.Blocks.Count == 0)
        {
            return;
        }

        // Text that moves to the earlier page keeps its faces: the rules travel with it.
        a.FontCss += b.FontCss;
        b.FontCss = string.Empty;

        // What stands at the foot of the first page after the text that goes on (a footnote, the source line or caption of a table) and a note that the
        // second page opens with to say the table continues are not part of the text: it continues past them. The footnotes and captions keep their page.
        List<SNode> tail = PeelTail(a.Blocks);
        List<SNode> marks = DropContinuedMarks(b.Blocks);
        List<SNode> lead = PeelLeadingDecorations(b.Blocks);
        SNode? row = ReadLoneRow(a, b);
        SNode? paragraph = row is null ? null : b.Blocks[0];
        if (row is not null)
        {
            b.Blocks[0] = row;
        }

        SNode? first = b.Blocks.Count > 0 ? b.Blocks[0] : null;
        try
        {
            JoinCore(a, b);
        }
        finally
        {
            if (row is not null && paragraph is not null && b.Blocks.Count > 0 && ReferenceEquals(b.Blocks[0], row))
            {
                // The row did not join the table after all: the line stays the paragraph it was.
                b.Blocks[0] = paragraph;
                first = paragraph;
            }

            a.Blocks.AddRange(tail);
            if (marks.Count > 0 && first is not null && b.Blocks.Count > 0 && ReferenceEquals(b.Blocks[0], first))
            {
                // The table did not continue, so the mark is the page's own text.
                b.Blocks.InsertRange(0, marks);
            }

            // The picture that opens every page stays at the top of its own page.
            b.Blocks.InsertRange(0, lead);
        }
    }

    /// <summary>
    /// The table the first page ends with may go on in one row at the top of the second page. That row has no table of its own on its page and is a
    /// paragraph there; when its words stand under the columns of the table above, it is written as a row, and the table join takes it from there.
    /// </summary>
    private static SNode? ReadLoneRow(SPage a, SPage b)
    {
        if (b.TopLine is not { } top || a.Blocks.Count == 0 || b.Blocks.Count == 0 || !ReferenceEquals(b.Blocks[0], top.Node) || a.Blocks[^1].Table is not { } previous)
        {
            return null;
        }

        // The paragraph is exactly the line: nothing was joined to it (a wrapped end, a note) that the row would lose.
        if (top.Node.Kids.Count > 0 || top.Node.Runs is not { Count: > 0 } runs || Squash(RunBuilder.PlainText(runs)) != Squash(string.Concat(top.Words.Select(static w => w.Text))))
        {
            return null;
        }

        return PdfHtmlTables.LoneRow(previous, top.Words, top.Alone) is { } table ? top.Build(table) : null;
    }

    /// <summary>
    /// A letterhead, logo or other decorative picture that opens a page (a picture that repeats on most pages) is not part of the text the
    /// page before goes on with: a paragraph the page break cut continues past it. It keeps its page.
    /// </summary>
    private static List<SNode> PeelLeadingDecorations(List<SNode> blocks)
    {
        var lead = new List<SNode>();
        int k = 0;
        while (k + 1 < blocks.Count && IsDecoration(blocks[k]))
        {
            k++;
        }

        // Only a text that starts in lower case is plainly the rest of a sentence; a picture between two paragraphs that could be either is a break.
        if (k > 0 && blocks[k].Tag == "p" && blocks[k].Runs is { Count: > 0 } runs && RunBuilder.PlainText(runs).TrimStart() is { Length: > 0 } text && char.IsLower(text[0]))
        {
            lead.AddRange(blocks.GetRange(0, k));
            blocks.RemoveRange(0, k);
        }

        return lead;
    }

    private static bool IsDecoration(SNode n) => n.Key is null && n.Tag == "div" && n.Get("class") == "decoration" && n.Kids.Count > 0 && n.Kids.All(static k => k.Tag == "figure");

    private static List<SNode> PeelTail(List<SNode> blocks)
    {
        var tail = new List<SNode>();
        while (blocks.Count > 1 && IsAside(blocks[^1]))
        {
            tail.Insert(0, blocks[^1]);
            blocks.RemoveAt(blocks.Count - 1);
        }

        return tail;
    }

    /// <summary>A footnote, or a short unmarked paragraph that is a caption or source line ("Table 2.", "Source: ...").</summary>
    private static bool IsAside(SNode n)
    {
        if (n.Key is not null)
        {
            return false;
        }

        // A picture that closes every page (a seal, a footer logo) is not text the next page goes on from.
        if (IsDecoration(n))
        {
            return true;
        }

        if (n.Tag == "aside" && n.Get("role") == "doc-footnote")
        {
            return true;
        }

        return n.Tag == "p" && n.Runs is { Count: > 0 } runs && RunBuilder.PlainText(runs) is { Length: <= 400 } text && UntaggedBuilder.CaptionLike(text);
    }

    /// <summary>A paragraph that only says the table above it goes on ("Table 5 (continued)") is page furniture of the continuation and is dropped.</summary>
    private static List<SNode> DropContinuedMarks(List<SNode> blocks)
    {
        var dropped = new List<SNode>();
        while (blocks.Count > 1 && blocks[0].Key is null && blocks[0].Tag == "p" && blocks[0].Runs is { Count: > 0 } runs && IsContinuedMark(RunBuilder.PlainText(runs)) && blocks.Skip(1).Any(static n => n.Tag == "table"))
        {
            dropped.Add(blocks[0]);
            blocks.RemoveAt(0);
        }

        return dropped;
    }

    private static bool IsContinuedMark(string text)
    {
        string t = text.Trim();
        return t.Length <= 80 && UntaggedBuilder.CaptionLike(t) && (t.Contains("continued", StringComparison.OrdinalIgnoreCase) || t.EndsWith("(cont.)", StringComparison.OrdinalIgnoreCase));
    }

    private static void JoinCore(SPage a, SPage b)
    {
        DropHeaderEcho(a, b);

        // Walk down the last element of the first page and the first element of the second while they are the same element (same structure element, or an
        // untagged paragraph or list that goes on).
        var pairs = new List<(SNode Left, SNode Right, List<SNode> RightList)>();
        List<SNode> left = a.Blocks;
        List<SNode> right = b.Blocks;
        while (left.Count > 0 && right.Count > 0 && pairs.Count < 256)
        {
            SNode x = left[^1];
            SNode y = right[0];
            if (!Same(x, y))
            {
                break;
            }

            pairs.Add((x, y, right));
            left = x.Kids;
            right = y.Kids;
        }

        // The unit that continues is the outermost matched element that is a text block, list or table; the containers above it (a document, a section)
        // stay with their own pages, so the rest of the second page is not pulled into the first.
        int unit = pairs.FindIndex(static p => IsUnit(p.Left.Tag));
        if (unit < 0)
        {
            return;
        }

        for (int k = pairs.Count - 1; k >= unit; k--)
        {
            (SNode x, SNode y, List<SNode> list) = pairs[k];
            if (x.Table is not null && y.Table is not null)
            {
                UntaggedBuilder.MergeTables(x, y);
                list.RemoveAt(0);
                continue;
            }

            if (x.Tag == "table" && HeadText(x) is { Length: > 0 } hx && HeadText(y) == hx)
            {
                // The header the table repeats on its next page is page furniture: the joined table has it once.
                y.Kids.RemoveAll(static k => k.Tag == "thead");
                if (x.Kids.Count > 0 && y.Kids.Count > 0 && x.Kids[^1].Key is { } kx && y.Kids[0].Key is { } ky && kx.Equals(ky) && x.Kids[^1].Tag == y.Kids[0].Tag)
                {
                    x.Kids[^1].Kids.AddRange(y.Kids[0].Kids);
                    y.Kids.RemoveAt(0);
                }
            }

            if (x.Runs is not null && y.Runs is not null)
            {
                RunBuilder.Append(x.Runs, y.Runs);
                x.OpenEnd = y.OpenEnd;
                x.FullEnd = y.FullEnd;
            }
            else if (y.Runs is not null)
            {
                x.Runs = y.Runs;
            }

            if (x.Tag is "ul" or "ol")
            {
                x.NextNumber = y.NextNumber;
            }

            x.Kids.AddRange(y.Kids);
            list.RemoveAt(0);
        }

        // A container the move left empty has nothing to show on the second page.
        for (int k = unit - 1; k >= 0; k--)
        {
            (SNode _, SNode y, List<SNode> list) = pairs[k];
            if (y.Kids.Count == 0 && y.Runs is null)
            {
                list.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// A table that goes on over a page break often repeats its header row at the top of the next page. When the next page starts with blocks that spell
    /// exactly the header of the table the first page ends with (a producer that did not mark the repeat as an artifact, so it comes through as headings or
    /// paragraphs) and a table follows them, the echo is page furniture for the join: it is dropped, so the table can continue. A header that arrives
    /// as the continuing table's own header rows is dropped in <see cref="Join"/>.
    /// </summary>
    private static void DropHeaderEcho(SPage a, SPage b)
    {
        List<SNode> la = a.Blocks;
        List<SNode> lb = b.Blocks;
        for (int guard = 0; guard < 8; guard++)
        {
            if (la.Count > 0 && la[^1].Tag.Length == 0 && la[^1].Runs is not { Count: > 0 } && la.Count == 1)
            {
                la = la[0].Kids;
            }

            if (lb.Count > 0 && lb[0].Tag.Length == 0 && lb[0].Runs is not { Count: > 0 } && lb.Count == 1)
            {
                lb = lb[0].Kids;
                continue;
            }

            break;
        }

        if (la.Count == 0 || lb.Count < 2)
        {
            return;
        }

        SNode last = la[^1];
        for (int d = 0; d < 8 && last.Tag != "table" && last.Kids.Count > 0; d++)
        {
            last = last.Kids[^1];
        }

        if (last.Tag != "table")
        {
            return;
        }

        SNode? thead = last.Kids.Find(static k => k.Tag == "thead");
        if (thead is null)
        {
            return;
        }

        // The header's cells, in order, without white space. The echo spells each of them once, in blocks before the table and, when the reading order
        // put a cell later than the rows, right after it; or it spells the whole header in one block.
        var cells = new List<string>();
        CollectCells(thead, cells);
        string head = string.Concat(cells);
        if (cells.Count == 0 || head.Length == 0)
        {
            return;
        }

        int t = lb.FindIndex(static n => n.Tag == "table");
        if (t < 1 || t > 32)
        {
            return;
        }

        var remaining = new List<string>(cells);
        var drop = new List<int>();
        for (int i = 0; i < t; i++)
        {
            string text = Squash(TextOf(lb[i]));
            if (text == head && drop.Count == 0 && i == t - 1)
            {
                remaining.Clear();
            }
            else if (!remaining.Remove(text))
            {
                return;
            }

            drop.Add(i);
        }

        for (int j = t + 1; j < lb.Count && remaining.Count > 0; j++)
        {
            if (remaining.Remove(Squash(TextOf(lb[j]))))
            {
                drop.Add(j);
            }
            else
            {
                break;
            }
        }

        if (remaining.Count > 0)
        {
            return;
        }

        for (int k = drop.Count - 1; k >= 0; k--)
        {
            lb.RemoveAt(drop[k]);
        }
    }

    private static void CollectCells(SNode n, List<string> cells)
    {
        var stack = new Stack<SNode>();
        stack.Push(n);
        int seen = 0;
        while (stack.Count > 0 && seen++ < 4096)
        {
            SNode x = stack.Pop();
            if (x.Tag is "th" or "td")
            {
                string text = Squash(TextOf(x));
                if (text.Length > 0)
                {
                    cells.Add(text);
                }

                continue;
            }

            for (int i = x.Kids.Count - 1; i >= 0; i--)
            {
                stack.Push(x.Kids[i]);
            }
        }
    }

    /// <summary>The text of a table's header row (the first <c>thead</c> row, or a first row of header cells only) without white space, or empty.</summary>
    private static string HeadText(SNode table)
    {
        SNode? head = table.Kids.Find(static k => k.Tag == "thead");
        if (head is null)
        {
            return string.Empty;
        }

        return Squash(TextOf(head));
    }

    private static string TextOf(SNode n)
    {
        var sb = new System.Text.StringBuilder();
        var stack = new Stack<SNode>();
        stack.Push(n);
        int seen = 0;
        while (stack.Count > 0 && seen++ < 4096)
        {
            SNode x = stack.Pop();
            if (x.Runs is not null)
            {
                sb.Append(RunBuilder.PlainText(x.Runs)).Append(' ');
            }

            for (int i = x.Kids.Count - 1; i >= 0; i--)
            {
                stack.Push(x.Kids[i]);
            }
        }

        return sb.ToString();
    }

    private static string Squash(string s) => string.Concat(s.Where(static c => !char.IsWhiteSpace(c)));

    private static bool IsUnit(string tag) =>
        tag is "p" or "ul" or "ol" or "table" or "aside" or "blockquote" or "figure" or "pre" or "figcaption" or "dl" || tag.Length == 2 && tag[0] == 'h' && tag[1] is >= '1' and <= '6';

    private static bool Same(SNode x, SNode y)
    {
        if (x.Key is not null || y.Key is not null)
        {
            return x.Key is not null && y.Key is not null && x.Key.Equals(y.Key) && x.Tag == y.Tag;
        }

        if (x.Table is not null && y.Table is not null)
        {
            return x.Tag == "table" && y.Tag == "table" && PdfHtmlTables.Continues(x.Table, y.Table, out _);
        }

        return UntaggedBuilder.Continues(x, y) || UntaggedBuilder.ContinuesList(x, y);
    }
}
