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

    private static string CssWith(string family) =>
        "body{font-family:" + family + ";line-height:1.5;max-width:50rem;margin:0 auto;padding:1rem}" +
        "img{max-width:100%;height:auto}figure{margin:1em 0}figcaption,caption{font-size:.9em;color:#444}" +
        ".page{border-bottom:1px solid #ccc;margin-bottom:2rem;padding-bottom:1rem}.page-marker{display:block;height:0}" +
        "p{margin:.5em 0}.header,.footer{color:#555;font-size:.85em}pre{white-space:pre-wrap}" +
        "table{border-collapse:collapse}td,th{border:1px solid #bbb;padding:.2em .5em;text-align:left}" +
        ".annotation{border-left:3px solid #ccc;padding-left:.75em;color:#444;font-size:.9em}" +
        "aside[role=doc-footnote]{font-size:.85em;margin:1em 0}.backlink::before{content:\"\\21A9\"}" +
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
            pc.Faces = SemanticFaces.Build(c);
        }

        PageObjects objects = PageObjects.For(doc, a);
        TagIndex? tags = doc.Facts.Tags;
        SPage page = tags is not null && TaggedBuilder.Coverage(a, tags) > 0 ? Mix(pc, objects, tags) : new UntaggedBuilder(pc, objects).Build();
        page.FontCss = pc.Faces?.Css ?? string.Empty;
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

        // Tagged elements with no text of their own (a figure) take the order of the element before them.
        var orderOf = new int[tagged.Count];
        int last = 0;
        for (int i = 0; i < tagged.Count; i++)
        {
            if (tagged[i].Order >= 0)
            {
                last = tagged[i].Order;
            }

            orderOf[i] = last;
        }

        var merged = new List<SNode>(tagged.Count + extra.Blocks.Count);
        int next = 0;
        foreach (SNode n in extra.Blocks)
        {
            while (next < tagged.Count && orderOf[next] <= n.Order)
            {
                merged.Add(tagged[next++]);
            }

            merged.Add(n);
        }

        while (next < tagged.Count)
        {
            merged.Add(tagged[next++]);
        }

        tagged.Clear();
        tagged.AddRange(merged);
        return page;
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
