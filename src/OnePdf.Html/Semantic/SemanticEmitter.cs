using System.Globalization;
using System.Text;
using OnePdf.Text;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// Reflowing output: each page is a <c>section</c> holding its blocks, in reading order, as paragraphs. A block whose text is the title of an outline
/// entry pointing at the page becomes a heading of the entry's depth. Words that lie under a link are wrapped in an anchor.
/// </summary>
internal sealed class SemanticEmitter : PageEmitter
{
    internal override string BodyClass => "onepdf-semantic";

    internal override string Css =>
        "body{font-family:system-ui,sans-serif;line-height:1.5;max-width:50rem;margin:0 auto;padding:1rem}" +
        ".page{border-bottom:1px solid #ccc;margin-bottom:2rem;padding-bottom:1rem}" +
        ".page p{margin:.5em 0}.page .header,.page .footer{color:#555;font-size:.85em}";

    internal override MutableNode Emit(EmitContext c)
    {
        HtmlBuilder b = c.Builder;
        PdfHtmlPageAnalysis a = c.Analysis;
        string n = (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture);
        MutableNode section = b.Element("section", ("id", "page-" + n), ("class", "page"), ("data-page", n));

        List<OutlineEntry>? outline = c.Document.Outline.TryGetValue(a.PageIndex, out List<OutlineEntry>? o) ? o : null;
        var used = new bool[a.Links.Count];
        foreach (PdfHtmlTextBlock block in a.Text.Blocks)
        {
            c.CancellationToken.ThrowIfCancellationRequested();
            if (block.Lines.Count == 0)
            {
                continue;
            }

            if (block.IsTable)
            {
                foreach (PdfHtmlTextLine line in block.Lines)
                {
                    MutableNode row = b.Add(section, "p", ("class", "row"));
                    AddInline(c, row, [line], used);
                }

                continue;
            }

            string tag = "p";
            string? cls = null;
            IReadOnlyList<PdfHtmlTextLine> lines = block.Lines;
            if (block.Role == PdfTextRole.Header)
            {
                cls = "header";
            }
            else if (block.Role == PdfTextRole.Footer)
            {
                cls = "footer";
            }
            else if (outline is not null)
            {
                // A heading is a block (or the first line of one) that reads exactly like an outline entry pointing at this page.
                string whole = DocumentContext.NormalizeKey(string.Join(' ', block.Lines.Select(static l => l.Text)));
                string firstLine = DocumentContext.NormalizeKey(block.Lines[0].Text);
                int at = outline.FindIndex(e => e.Key == whole);
                int take = block.Lines.Count;
                if (at < 0)
                {
                    at = outline.FindIndex(e => e.Key == firstLine);
                    take = 1;
                }

                if (at >= 0)
                {
                    string h = "h" + Math.Clamp(outline[at].Level, 1, 6).ToString(CultureInfo.InvariantCulture);
                    outline.RemoveAt(at);
                    MutableNode headingEl = b.Add(section, h);
                    SetDirection(headingEl, block);
                    AddInline(c, headingEl, [.. block.Lines.Take(take)], used);
                    lines = [.. block.Lines.Skip(take)];
                }
            }

            if (lines.Count == 0)
            {
                continue;
            }

            MutableNode el = b.Add(section, tag);
            if (cls is not null)
            {
                el.SetAttribute("class", cls);
            }

            SetDirection(el, block);
            AddInline(c, el, lines, used);
        }

        for (int i = 0; i < used.Length; i++)
        {
            if (!used[i])
            {
                c.Report(PdfSeverity.Info, "link-unplaced", "a link that covers no text was left out of the reflowing output");
            }
        }

        return section;
    }

    private static void SetDirection(MutableNode el, PdfHtmlTextBlock block)
    {
        if (block.Direction == PdfTextDirection.RightToLeft)
        {
            el.SetAttribute("dir", "rtl");
        }
    }

    private static void AddInline(EmitContext c, MutableNode parent, IReadOnlyList<PdfHtmlTextLine> lines, bool[] used)
    {
        HtmlBuilder b = c.Builder;
        var text = new StringBuilder();
        MutableNode current = parent;
        int currentLink = -1;
        bool first = true;

        void Flush()
        {
            if (text.Length > 0)
            {
                b.AddText(current, text.ToString());
                text.Clear();
            }
        }

        foreach (PdfHtmlTextLine line in lines)
        {
            foreach (PdfHtmlTextWord w in line.Words)
            {
                if (w.Text.Length == 0)
                {
                    continue;
                }

                int link = FindLink(c.Analysis.Links, w.Bounds);
                string? href = link >= 0 ? c.ResolveHref(c.Analysis.Links[link]) : null;
                if (href is null)
                {
                    link = -1;
                }

                if (link != currentLink)
                {
                    // The separating space belongs outside the anchor, so the link text is the words only.
                    if (!first)
                    {
                        text.Append(' ');
                    }

                    Flush();
                    current = parent;
                    if (link >= 0)
                    {
                        current = b.Add(parent, "a", ("href", href!), ("rel", "noopener noreferrer"));
                        used[link] = true;
                    }

                    currentLink = link;
                }
                else if (!first)
                {
                    text.Append(' ');
                }

                text.Append(w.Text);
                first = false;
            }
        }

        Flush();
    }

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
