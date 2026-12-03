using OnePdf.Text;

namespace OnePdf.Html;

// Joining, placing and attaching: what happens to the nodes of a page once its blocks are turned into paragraphs, lists and notes.
internal sealed partial class UntaggedBuilder
{
    /// <summary>Whether paragraph <paramref name="b"/> goes on where <paramref name="a"/> stopped (a column or page break cut a sentence).</summary>
    internal static bool Continues(SNode a, SNode b)
    {
        if (a.Tag != "p" || b.Tag != "p" || a.Runs is not { Count: > 0 } || b.Runs is not { Count: > 0 } || a.Entry || b.Entry)
        {
            return false;
        }

        if (Math.Abs(a.Size - b.Size) > Math.Max(0.8, a.Size * 0.06) || a.Get("dir") != b.Get("dir") || a.Get("class") is not null || b.Get("class") is not null)
        {
            return false;
        }

        return (a.OpenEnd || a.FullEnd) && b.LowerStart || a.OpenEnd && b.OpenStart && !b.StartsUpper;
    }

    private static bool SameLook(SNode a, SNode b) =>
        a.Tag == "p" && b.Tag == "p" && a.Runs is { Count: > 0 } && Math.Abs(a.Size - b.Size) <= Math.Max(0.8, a.Size * 0.06) && a.Get("dir") == b.Get("dir")
        && a.Get("class") is null && b.Get("class") is null;

    /// <summary>Whether list <paramref name="b"/> is the rest of list <paramref name="a"/>.</summary>
    internal static bool ContinuesList(SNode a, SNode b)
    {
        if (a.Tag != b.Tag || a.Tag is not ("ul" or "ol") || Math.Abs(a.Left - b.Left) > 3)
        {
            return false;
        }

        if (a.Tag == "ul")
        {
            return true;
        }

        int start = int.TryParse(b.Get("start"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 1;
        return start == a.NextNumber && a.Get("type") == b.Get("type");
    }

    /// <summary>Whether ordered list <paramref name="b"/> numbers on from list <paramref name="a"/>, wherever it stands.</summary>
    private static bool ListContinues(SNode a, SNode b)
    {
        int start = int.TryParse(b.Get("start"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 1;
        return start == a.NextNumber && a.Get("type") == b.Get("type");
    }

    private void MergeLists()
    {
        for (int i = 0; i + 1 < _flow.Count;)
        {
            Flow a = _flow[i];
            Flow b = _flow[i + 1];
            // A list that runs on at the top of the next column (the next list starts higher than this one ends) is the same list.
            bool nextColumn = a.Node.Tag == b.Node.Tag && a.Node.Tag is "ul" or "ol" && b.Bounds.Top > a.Bounds.Bottom + Body && b.Bounds.Left > a.Bounds.Right - Body
                && (a.Node.Tag == "ul" || ListContinues(a.Node, b.Node));
            if (ContinuesList(a.Node, b.Node) && a.Bounds.Bottom - b.Bounds.Top < Body * 2.5 || nextColumn)
            {
                a.Node.Kids.AddRange(b.Node.Kids);
                a.Node.NextNumber = b.Node.NextNumber;
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }
    }

    /// <summary>
    /// A heading set over several lines arrives as one heading per line when the extraction cut it into blocks: lines of one level that stand
    /// together are one heading. One that grows to several sentences' length is body text set large (a slide's statement), not a heading.
    /// </summary>
    private void MergeHeadings()
    {
        for (int i = 0; i + 1 < _flow.Count;)
        {
            Flow a = _flow[i];
            Flow b = _flow[i + 1];
            if (a.Node.Tag == b.Node.Tag && a.Node.Tag.Length == 2 && a.Node.Tag[0] == 'h' && a.Node.Runs is { Count: > 0 } && b.Node.Runs is { Count: > 0 }
                && Math.Abs(a.Node.Size - b.Node.Size) < Math.Max(0.8, a.Node.Size * 0.06) && a.Node.Get("dir") == b.Node.Get("dir")
                && a.Bounds.Bottom - b.Bounds.Top is var gap && gap > -a.Node.Size * 0.3 && gap < a.Node.Size * 0.7
                && Math.Abs(a.Node.Left - b.Node.Left) < a.Node.Size * 1.5 && !EndsTerminal(RunBuilder.PlainText(a.Node.Runs)))
            {
                RunBuilder.Append(a.Node.Runs, b.Node.Runs);
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }

        foreach (Flow f in _flow)
        {
            if (f.Node.Tag.Length == 2 && f.Node.Tag[0] == 'h' && f.Node.Runs is { Count: > 0 } r && !_outlineTitles.Contains(DocumentContext.NormalizeKey(RunBuilder.PlainText(r))))
            {
                int chars = RunBuilder.PlainText(r).Length;
                // Lines of text turned a quarter stack across the box, not down it.
                double across = (f.Turn & 1) != 0 ? f.Bounds.Right - f.Bounds.Left : f.Bounds.Top - f.Bounds.Bottom;
                double lines = Math.Max(1, across / (f.Node.Size * 1.1));
                if (lines > 3.2 || chars > 200 || lines > 2.2 && chars > 120)
                {
                    f.Node.Tag = "p";
                }
            }
        }
    }

    private void MergeBlockContinuations()
    {
        for (int i = 0; i + 1 < _flow.Count;)
        {
            Flow a = _flow[i];
            Flow b = _flow[i + 1];
            // Two paragraphs the extraction cut apart with no more space between them than between lines, the first not at a sentence end, are one.
            bool tight = !a.Node.Entry && !b.Node.Entry && a.Node.OpenEnd && a.Bounds.Bottom - b.Bounds.Top is var gap && gap > -a.Node.Size * 0.3 && gap < a.Node.Size * 0.5
                && Math.Abs(a.Node.Left - b.Node.Left) < a.Node.Size * 0.6 && b.Node.Runs is { Count: > 0 } && SameLook(a.Node, b.Node)
                // The first piece reaches as far as the second: a short line that was ended on purpose (a title's) is not cut text.
                && a.Node.Right >= b.Node.Right - a.Node.Size * 1.5;
            if (a.Node.Tag == "p" && b.Node.Tag == "p" && (Continues(a.Node, b.Node) && b.Node.LowerStart || tight))
            {
                RunBuilder.Append(a.Node.Runs!, b.Node.Runs!);
                a.Node.OpenEnd = b.Node.OpenEnd;
                a.Node.FullEnd = b.Node.FullEnd;
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            // A list item the page or column ended in the middle of a sentence goes on in the paragraph that opens the next column in lower case.
            if (a.Node.Tag is "ul" or "ol" && b.Node.Tag == "p" && b.Node.LowerStart && b.Node.Runs is { Count: > 0 } && LastItemText(a.Node) is { Runs: { Count: > 0 } itemRuns } itemText
                && !EndsTerminal(RunBuilder.PlainText(itemRuns)))
            {
                RunBuilder.Append(itemText.Runs!, b.Node.Runs);
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }
    }

    /// <summary>The text node of the last item of a list, however deeply the last item's own sublists nest.</summary>
    private static SNode? LastItemText(SNode list)
    {
        SNode node = list;
        for (int depth = 0; depth < 64; depth++)
        {
            if (node.Kids.Count == 0)
            {
                return null;
            }

            SNode li = node.Kids[^1];
            if (li.Kids.Count > 1 && li.Kids[^1].Tag is "ul" or "ol")
            {
                node = li.Kids[^1];
                continue;
            }

            return li.Kids.Count > 0 ? li.Kids[0] : null;
        }

        return null;
    }

    // ------------------------------------------------------------------ labels set apart from their text

    /// <summary>
    /// A caption label ("Figure 2.", "Table 1.") or a note letter or number ("a", "1") that the text layer holds as a block of its own, with the text it
    /// introduces standing right of it on the same baseline, is put back in front of that text, so "Figure 2. Selected wind observations" is one paragraph.
    /// The merged block takes the place of the text's block in the flow.
    /// </summary>
    private static List<(object Item, int Order)> JoinLabels(List<(object Item, int Order)> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: 1 } lb || !IsLabel(lb.Lines[0]))
            {
                continue;
            }

            PdfHtmlTextLine label = lb.Lines[0];
            double height = label.Bounds.Top - label.Bounds.Bottom;
            int best = -1;
            double bestGap = double.MaxValue;
            for (int j = 0; j < items.Count; j++)
            {
                if (j == i || items[j].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 } pb || pb.Lines[0] is not { IsVertical: false } first
                    || first.Direction != label.Direction || first.Words.Count == 0)
                {
                    continue;
                }

                double gap = first.Bounds.Left - label.Bounds.Right;
                double overlap = Math.Min(first.Bounds.Top, label.Bounds.Top) - Math.Max(first.Bounds.Bottom, label.Bounds.Bottom);
                double fh = first.Bounds.Top - first.Bounds.Bottom;
                if (label.Direction == PdfTextDirection.LeftToRight && gap >= -1 && gap <= Math.Max(height, fh) * 3.2 && overlap >= 0.6 * Math.Min(height, fh) && gap < bestGap)
                {
                    best = j;
                    bestGap = gap;
                }
            }

            if (best < 0)
            {
                continue;
            }

            var pb2 = (PdfHtmlTextBlock)items[best].Item;
            PdfHtmlTextLine head = pb2.Lines[0];
            var words = new List<PdfHtmlTextWord>(label.Words.Count + head.Words.Count);
            words.AddRange(label.Words);
            words.AddRange(head.Words);
            var lines = new List<PdfHtmlTextLine>(pb2.Lines)
            {
                [0] = new PdfHtmlTextLine(words, Union(label.Bounds, head.Bounds), head.Direction, false),
            };
            var merged = new PdfHtmlTextBlock(lines, Union(lb.Bounds, pb2.Bounds), pb2.Role, false) { Kind = pb2.Kind };
            // A caption read before a table that the text it introduces comes after (the caption's two halves are cut by the table's header in the reading
            // order) stays above the table it sits over.
            int at = best;
            if (i < best && Enumerable.Range(i + 1, best - i - 1).All(k => items[k].Item is PdfHtmlTable t && t.Bounds.Top <= merged.Bounds.Bottom + 1))
            {
                at = i;
            }

            if (at == i)
            {
                items[i] = (merged, items[best].Order);
                items.RemoveAt(best);
            }
            else
            {
                items[best] = (merged, items[best].Order);
                items.RemoveAt(i);
            }

            i--;
        }

        return items;
    }

    /// <summary>
    /// A small letter or number raised above the baseline of the line that follows it (the "a" of a table note, a footnote number) that the text layer holds as a
    /// line of its own, with that line starting right after it, becomes the first word of that line; the run style then writes it as a superscript.
    /// </summary>
    private static List<PdfHtmlTextLine> JoinRaisedLabels(List<PdfHtmlTextLine> lines)
    {
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            PdfHtmlTextLine a = lines[i];
            PdfHtmlTextLine b = lines[i + 1];
            if (a.IsVertical || b.IsVertical || a.Direction != PdfTextDirection.LeftToRight || b.Direction != PdfTextDirection.LeftToRight || a.Words.Count != 1 || b.Words.Count == 0)
            {
                continue;
            }

            PdfHtmlTextWord w = a.Words[0];
            double ah = a.Bounds.Top - a.Bounds.Bottom;
            double bh = b.Bounds.Top - b.Bounds.Bottom;
            double gap = b.Bounds.Left - a.Bounds.Right;
            double overlap = Math.Min(a.Bounds.Top, b.Bounds.Top) - Math.Max(a.Bounds.Bottom, b.Bounds.Bottom);
            bool mark = w.Text.Length <= 2 && w.Text.All(char.IsLetterOrDigit);
            bool raised = a.Bounds.Bottom > b.Bounds.Bottom + bh * 0.1 && a.Bounds.Top > b.Bounds.Top - bh * 0.3 && w.FontSize > 0 && b.Words[0].FontSize > 0 && w.FontSize < b.Words[0].FontSize * 0.8;
            if (mark && raised && gap >= -1 && gap <= bh * 1.2 && overlap >= 0.5 * ah)
            {
                var words = new List<PdfHtmlTextWord>(b.Words.Count + 1) { w };
                words.AddRange(b.Words);
                lines[i] = new PdfHtmlTextLine(words, Union(a.Bounds, b.Bounds), b.Direction, false);
                lines.RemoveAt(i + 1);
            }
        }

        return lines;
    }

    private static bool IsLabel(PdfHtmlTextLine line)
    {
        string t = line.Text.Trim();
        if (t.Length == 0 || t.Length > 14 || line.IsVertical)
        {
            return false;
        }

        if (t.Length <= 2 && !t.Any(char.IsWhiteSpace))
        {
            // A note letter, digit or mark; the line's neighbour decides whether it is a note or noise.
            return char.IsLetterOrDigit(t[0]) && (t.Length == 1 || char.IsLetterOrDigit(t[1]) || t[1] is '.' or ')');
        }

        return !t.Contains(' ', StringComparison.Ordinal) || t.Count(char.IsWhiteSpace) <= 1 ? CaptionLike(t) : false;
    }

    // ------------------------------------------------------------------ images, fields, comments

    private void PlaceObjects()
    {
        EmitContext c = _p.Context;
        PdfHtmlPageAnalysis a = _p.Analysis;
        double pageArea = a.Width * a.Height;
        int words = a.Text.Blocks.Sum(static b => b.Lines.Sum(static l => l.Words.Count));
        foreach (PageImage im in _objects.Images)
        {
            c.CancellationToken.ThrowIfCancellationRequested();
            double w = im.Bounds.Right - im.Bounds.Left;
            double h = im.Bounds.Top - im.Bounds.Bottom;
            if (w < 12 || h < 12)
            {
                continue;
            }

            if (w * h >= pageArea * 0.8 && words >= 10)
            {
                // A picture of the whole page under real text is a scan or a background; the text carries the page.
                continue;
            }

            SNode? fig = SemanticImages.Figure(c, im, null);
            if (fig is null)
            {
                continue;
            }

            int at = InsertIndex(im.Bounds);
            _flow.Insert(at, new Flow(fig, im.Bounds));
            AttachCaption(at);
        }

        foreach (FigureRegion g in _figures)
        {
            int at = InsertIndex(g.Bounds);
            _flow.Insert(at, new Flow(g.Node!, g.Bounds));
            AttachCaption(at);
            if (g.Node!.Kids.Find(static k => k.Tag == "span") is { Runs: { Count: > 0 } labels })
            {
                // The picture is one image to assistive technology, named by its caption or else by its labels; the labels stay in the page as text for find and copy.
                SNode? cap = g.Node.Kids.Find(static k => k.Tag == "figcaption");
                string name = RunBuilder.PlainText(cap?.Runs ?? labels);
                g.Node.Set("role", "img").Set("aria-label", name.Length <= 200 ? name : name[..200]);
            }
        }

        if (c.Options.FormFields != PdfHtmlFormFields.None)
        {
            foreach (PageField f in _objects.Fields)
            {
                SNode? node = FieldNode(f, c.Options.FormFields == PdfHtmlFormFields.Controls);
                if (node is not null)
                {
                    _flow.Insert(InsertIndex(f.Bounds), new Flow(node, f.Bounds));
                }
            }
        }

        if (c.Options.Annotations)
        {
            foreach (PageNote n in _objects.Notes)
            {
                var aside = new SNode("aside");
                aside.Set("class", "annotation").Set("data-annotation", n.Subtype.Length <= 40 && n.Subtype.All(char.IsAsciiLetterOrDigit) ? n.Subtype : "Other");
                var p = new SNode("p") { Runs = [] };
                if (!string.IsNullOrWhiteSpace(n.Author))
                {
                    p.Runs.Add(new SRun { Text = n.Author.Trim() + ":", Bold = true });
                }

                p.Runs.Add(new SRun { Text = n.Text.Trim(), SpaceBefore = p.Runs.Count > 0 });
                aside.Kids.Add(p);
                _flow.Insert(InsertIndex(n.Bounds), new Flow(aside, n.Bounds));
            }
        }
    }

    /// <summary>
    /// Where an object that has a place on the page goes in the reading order: after the last item above it in its own column, else before the first item
    /// below it in that column, else by height among all items.
    /// </summary>
    private int InsertIndex(PdfRectangle b)
    {
        double tol = Math.Max(2, Body * 0.5);
        int lastAbove = -1;
        int firstBelow = -1;
        for (int i = 0; i < _flow.Count; i++)
        {
            PdfRectangle f = _flow[i].Bounds;
            double overlap = Math.Min(f.Right, b.Right) - Math.Max(f.Left, b.Left);
            double narrow = Math.Min(f.Right - f.Left, b.Right - b.Left);
            if (narrow <= 0 || overlap < narrow * 0.4)
            {
                continue;
            }

            if (f.Bottom >= b.Top - tol)
            {
                lastAbove = i;
            }
            else if (firstBelow < 0)
            {
                firstBelow = i;
            }
        }

        if (lastAbove >= 0)
        {
            return lastAbove + 1;
        }

        if (firstBelow >= 0)
        {
            return firstBelow;
        }

        int at = 0;
        for (int i = 0; i < _flow.Count; i++)
        {
            if (_flow[i].Bounds.Bottom >= b.Top - tol)
            {
                at = i + 1;
            }
        }

        return at;
    }

    private void AttachCaption(int figureAt)
    {
        Flow fig = _flow[figureAt];
        for (int d = 1; d >= -1; d -= 2)
        {
            int j = figureAt + d;
            if (j < 0 || j >= _flow.Count)
            {
                continue;
            }

            Flow cand = _flow[j];
            if (cand.Node.Tag != "p" || cand.Node.Runs is not { Count: > 0 } runs || !CaptionLike(RunBuilder.PlainText(runs)))
            {
                continue;
            }

            double overlap = Math.Min(cand.Bounds.Right, fig.Bounds.Right) - Math.Max(cand.Bounds.Left, fig.Bounds.Left);
            double gap = d > 0 ? fig.Bounds.Bottom - cand.Bounds.Top : cand.Bounds.Bottom - fig.Bounds.Top;
            if (overlap < (cand.Bounds.Right - cand.Bounds.Left) * 0.3 || gap > Body * 3 || gap < -Body * 0.5)
            {
                continue;
            }

            var cap = new SNode("figcaption") { Runs = runs };
            cap.Attrs = cand.Node.Attrs;
            fig.Node.Kids.Add(cap);
            fig.Bounds = Union(fig.Bounds, cand.Bounds);
            _flow.RemoveAt(j);
            return;
        }
    }

    internal static SNode? FieldNode(PageField f, bool controls)
    {
        string label = string.IsNullOrWhiteSpace(f.Name) ? "Field" : f.Name;
        string value = f.Kind is PdfFieldKind.ComboBox or PdfFieldKind.ListBox && f.Selected.Count > 0 ? string.Join(", ", f.Selected) : f.Value ?? string.Empty;
        var p = new SNode("p");
        p.Set("class", "field");
        if (!controls)
        {
            p.Runs = [new SRun { Text = label + ":", Bold = true }];
            string shown = f.Kind is PdfFieldKind.CheckBox or PdfFieldKind.RadioButton ? (f.IsChecked ? "\u2611" : "\u2610") : value;
            if (shown.Length > 0)
            {
                p.Runs.Add(new SRun { Text = shown, SpaceBefore = true });
            }

            return p;
        }

        var lab = new SNode("label") { Runs = [new SRun { Text = label }] };
        SNode input;
        switch (f.Kind)
        {
            case PdfFieldKind.CheckBox or PdfFieldKind.RadioButton:
                input = new SNode("input");
                input.Set("type", f.Kind == PdfFieldKind.CheckBox ? "checkbox" : "radio").Set("name", f.Name);
                if (f.IsChecked)
                {
                    input.Set("checked", string.Empty);
                }

                break;
            case PdfFieldKind.ComboBox or PdfFieldKind.ListBox:
                input = new SNode("select");
                input.Set("name", f.Name);
                foreach (string o in f.Options)
                {
                    var opt = new SNode("option") { Runs = [new SRun { Text = o }] };
                    if (f.Selected.Contains(o))
                    {
                        opt.Set("selected", string.Empty);
                    }

                    input.Kids.Add(opt);
                }

                break;
            default:
                if (f.Multiline)
                {
                    input = new SNode("textarea") { Runs = value.Length > 0 ? [new SRun { Text = value }] : null };
                    input.Set("name", f.Name);
                }
                else
                {
                    input = new SNode("input");
                    input.Set("type", "text").Set("name", f.Name).Set("value", value);
                }

                break;
        }

        if (f.ReadOnly)
        {
            input.Set(input.Tag == "select" ? "disabled" : "readonly", string.Empty);
        }

        lab.Kids.Add(input);
        p.Kids.Add(lab);
        return p;
    }
}
