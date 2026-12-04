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

        // A web or e-mail address on a line of its own is a line of its own (a DOI under a title), not the end of the text before it.
        if (RunBuilder.PlainText(b.Runs).Trim() is { Length: > 0 } bt && !bt.Contains(' ', StringComparison.Ordinal) && IsAddress(bt))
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
            PdfRectangle tail = a.Tail ?? a.Bounds;
            // A list that runs on at the top of the next column (the next list starts higher than this one ends) is the same list.
            bool nextColumn = a.Node.Tag == b.Node.Tag && a.Node.Tag is "ul" or "ol" && b.Bounds.Top > tail.Bottom + Body && b.Bounds.Left > tail.Right - Body
                && (a.Node.Tag == "ul" || ListContinues(a.Node, b.Node));
            // The lists of the column it went on in go on from its last part, not from its first.
            bool inTail = a.Tail is not null && a.Node.Tag == "ul" && b.Node.Tag == "ul" && Math.Abs(b.Node.Left - TailLeft(a)) <= 3 && tail.Bottom - b.Bounds.Top < Body * 2.5;
            if (ContinuesList(a.Node, b.Node) && a.Bounds.Bottom - b.Bounds.Top < Body * 2.5 || nextColumn || inTail)
            {
                a.Node.Kids.AddRange(b.Node.Kids);
                a.Node.NextNumber = b.Node.NextNumber;
                a.Tail = nextColumn || inTail ? b.Bounds : a.Tail;
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            if (TryNest(a, b))
            {
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }
    }

    /// <summary>
    /// A list that stands right under another and is indented past its bullets is the sub-list of that list's last item: the extraction cuts a slide's
    /// large bullets and the small ones under them into blocks of their own, each of which came out as a list of one. The item it joins is the deepest
    /// last item whose own bullet stands left of the new list.
    /// </summary>
    private bool TryNest(Flow a, Flow b)
    {
        if (a.Node.Tag is not ("ul" or "ol") || b.Node.Tag is not ("ul" or "ol") || a.Tail is not null || b.Tail is not null || a.Node.Kids.Count == 0)
        {
            return false;
        }

        double indent = b.Node.Left - a.Node.Left;
        if (indent <= 3 || indent > Body * 8 || a.Bounds.Bottom - b.Bounds.Top >= Body * 2.5 || b.Bounds.Top > a.Bounds.Bottom + Body * 0.5)
        {
            return false;
        }

        SNode list = a.Node;
        SNode host = list.Kids[^1];
        for (int depth = 0; depth < 64; depth++)
        {
            host = list.Kids[^1];
            if (host.Kids.Count > 1 && host.Kids[^1] is { Tag: "ul" or "ol" } sub && sub.Kids.Count > 0)
            {
                double subLeft = ListLeft(sub, _markers);
                if (subLeft + 3 < b.Node.Left)
                {
                    list = sub;
                    continue;
                }

                // At the sub-list's own indent: more of that list (the extraction cut it into blocks), not a list in a list.
                if (Math.Abs(subLeft - b.Node.Left) <= 3 && sub.Tag == b.Node.Tag && (sub.Tag == "ul" || ListContinues(sub, b.Node)))
                {
                    sub.Kids.AddRange(b.Node.Kids);
                    sub.NextNumber = b.Node.NextNumber;
                    return true;
                }
            }

            break;
        }

        host.Kids.Add(b.Node);
        return true;
    }

    private static double TailLeft(Flow f) => f.Tail is { } t ? t.Left : f.Node.Left;

    /// <summary>
    /// A heading set over several lines arrives as one heading per line when the extraction cut it into blocks: lines of one level that stand
    /// together are one heading. One that grows to several sentences' length is body text set large (a slide's statement), not a heading.
    /// </summary>
    private void MergeHeadings()
    {
        for (int i = 0; i + 1 < _flow.Count;)
        {
            // Three or more centred heading lines that would merge into something too tall to be a heading are a cover's stack of lines (title, subtitle,
            // author), each its own paragraph, as an address block is.
            if (CentredHeadingStack(i) is int end and > 0)
            {
                for (int k = i; k <= end; k++)
                {
                    _flow[k].Node.Tag = "p";
                }

                i = end + 1;
                continue;
            }

            Flow a = _flow[i];
            Flow b = _flow[i + 1];
            if (HeadingsJoin(a, a.Bounds, RunBuilder.PlainText(a.Node.Runs ?? []), b))
            {
                RunBuilder.Append(a.Node.Runs!, b.Node.Runs!);
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }

        foreach (Flow f in _flow)
        {
            if (f.Node.Tag.Length == 2 && f.Node.Tag[0] == 'h' && f.Node.Runs is { Count: > 0 } r && !_outlineTitles.Contains(DocumentContext.NormalizeKey(RunBuilder.PlainText(r)))
                && TooTallForHeading(f, f.Bounds, RunBuilder.PlainText(r).Length))
            {
                f.Node.Tag = "p";
            }
        }
    }

    /// <summary>True when heading flow <paramref name="b"/> goes on from <paramref name="a"/> (whose text so far ends in <paramref name="aText"/> and which fills <paramref name="aBounds"/>).</summary>
    private static bool HeadingsJoin(Flow a, PdfRectangle aBounds, string aText, Flow b) =>
        a.Node.Tag == b.Node.Tag && a.Node.Tag.Length == 2 && a.Node.Tag[0] == 'h' && a.Node.Runs is { Count: > 0 } && b.Node.Runs is { Count: > 0 }
        && Math.Abs(a.Node.Size - b.Node.Size) < Math.Max(0.8, a.Node.Size * 0.06) && a.Node.Get("dir") == b.Node.Get("dir")
        && aBounds.Bottom - b.Bounds.Top is var gap && gap > -a.Node.Size * 0.3 && gap < a.Node.Size * 0.7
        && Math.Abs(a.Node.Left - b.Node.Left) < a.Node.Size * 1.5 && !EndsTerminal(aText);

    /// <summary>A heading that is several sentences long, or whose lines would stack taller than a heading is, is body text set large.</summary>
    private static bool TooTallForHeading(Flow f, PdfRectangle bounds, int chars)
    {
        // Lines of text turned a quarter stack across the box, not down it.
        double across = (f.Turn & 1) != 0 ? bounds.Right - bounds.Left : bounds.Top - bounds.Bottom;
        double lines = Math.Max(1, across / (f.Node.Size * 1.1));
        return lines > 3.2 || chars > 200 || lines > 2.2 && chars > 120;
    }

    /// <summary>
    /// The index of the last flow of a chain of at least three single heading lines starting at <paramref name="start"/> that would merge into a heading too
    /// tall to stay one and whose lines sit on one centre line at different left edges; 0 when there is no such chain.
    /// </summary>
    private int CentredHeadingStack(int start)
    {
        Flow first = _flow[start];
        if (first.Node.Tag.Length != 2 || first.Node.Tag[0] != 'h' || first.Turn != 0 || first.Node.Runs is not { Count: > 0 })
        {
            return 0;
        }

        PdfRectangle bounds = first.Bounds;
        int end = start;
        string text = RunBuilder.PlainText(first.Node.Runs);
        int chars = text.Length;
        while (end + 1 < _flow.Count && HeadingsJoin(first, bounds, text, _flow[end + 1]))
        {
            Flow n = _flow[end + 1];
            bounds = Union(bounds, n.Bounds);
            text = RunBuilder.PlainText(n.Node.Runs!);
            chars += text.Length;
            end++;
        }

        if (end - start < 2 || !TooTallForHeading(first, bounds, chars))
        {
            return 0;
        }

        double size = first.Node.Size;
        double axis = (bounds.Left + bounds.Right) / 2;
        double minLeft = double.MaxValue;
        double maxLeft = double.MinValue;
        for (int k = start; k <= end; k++)
        {
            Flow f = _flow[k];
            if (Math.Abs((f.Bounds.Left + f.Bounds.Right) / 2 - axis) > size * 0.6 || _outlineTitles.Contains(DocumentContext.NormalizeKey(RunBuilder.PlainText(f.Node.Runs!))))
            {
                return 0;
            }

            minLeft = Math.Min(minLeft, f.Bounds.Left);
            maxLeft = Math.Max(maxLeft, f.Bounds.Left);
        }

        return maxLeft - minLeft > size * 1.0 ? end : 0;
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
                && a.Node.Right >= b.Node.Right - a.Node.Size * 1.5
                // A piece cut from running text reaches most of the width that running text does; a short line (one of a centred list of names) was ended on purpose.
                && (_p.Stats.BodyMeasure <= 0 || a.Bounds.Right - a.Bounds.Left >= _p.Stats.BodyMeasure * 0.6);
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

            // The wrapped end of a list item that the extraction cut into a block of its own: right under the item, indented past its bullet, the item not
            // finished, and the same type size.
            if (a.Node.Tag is "ul" or "ol" && b.Node.Tag == "p" && !b.Node.Entry && b.Node.Runs is { Count: > 0 } && LastItem(a.Node) is { } li && _markers.TryGetValue(li, out Marker? lm)
                && li.Kids.Count > 0 && li.Kids[0] is { Runs: { Count: > 0 } liRuns } liText && li.Kids.Count == 1 && !EndsTerminal(RunBuilder.PlainText(liRuns))
                && b.Node.Left > lm.Left + b.Node.Size * 0.5 && Math.Abs(b.Node.Size - li.Size) <= Math.Max(0.8, li.Size * 0.06)
                && a.Bounds.Bottom - b.Bounds.Top is var itemGap && itemGap > -b.Node.Size * 0.3 && itemGap < b.Node.Size * 0.9 && b.Node.Right - b.Node.Left < (a.Bounds.Right - lm.Left))
            {
                RunBuilder.Append(liText.Runs!, b.Node.Runs);
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }
    }

    private static SNode? LastItem(SNode list)
    {
        SNode node = list;
        for (int depth = 0; depth < 64 && node.Kids.Count > 0; depth++)
        {
            SNode li = node.Kids[^1];
            if (li.Kids.Count > 1 && li.Kids[^1].Tag is "ul" or "ol")
            {
                node = li.Kids[^1];
                continue;
            }

            return li;
        }

        return null;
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
    /// Rows of two columns of running text that the text layer read across, one row per block (the left column's paragraph and, level with it, a figure's
    /// caption in the right column): at least four rows in a row whose columns start at the same places, with at least a fifth of each column's cells not ending
    /// a sentence (wrapped lines, where a form's label and value, or a list of entries, end where they end). Each column becomes a block of its own: the left
    /// column first, the right one after the blocks that go on in the left column right below the rows.
    /// </summary>
    private static List<(object Item, int Order)> SplitSpanningColumns(List<(object Item, int Order)> items)
    {
        const int MinRows = 4;
        List<(object Item, int Order)>? result = null;
        int i = 0;
        int copied = 0;
        while (i < items.Count)
        {
            if (!TryRows(items, i, MinRows, out int end, out double gutter, out List<List<PdfHtmlTextWord>> left, out List<List<PdfHtmlTextWord>> right))
            {
                i++;
                continue;
            }

            var first = (PdfHtmlTextBlock)items[i].Item;

            result ??= new List<(object, int)>(items.Count + 2);
            for (; copied < i; copied++)
            {
                result.Add(items[copied]);
            }

            PdfHtmlTextBlock lb = ColumnBlock(left, first);
            PdfHtmlTextBlock rb = ColumnBlock(right, first);
            int order = items[i].Order;
            result.Add((lb, order));
            // The left column goes on, below the rows, in the blocks that stay left of the gutter.
            int k = end;
            while (k < items.Count && items[k].Item is PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 } nb && nb.Role == first.Role && nb.Bounds.Right <= gutter + 1
                && nb.Bounds.Left >= lb.Bounds.Left - 3 && nb.Bounds.Top <= lb.Bounds.Bottom + 3)
            {
                result.Add(items[k]);
                k++;
            }

            result.Add((rb, order));
            copied = k;
            i = k;
        }

        if (result is null)
        {
            return items;
        }

        for (; copied < items.Count; copied++)
        {
            result.Add(items[copied]);
        }

        return result;
    }

    private static PdfHtmlTextBlock ColumnBlock(List<List<PdfHtmlTextWord>> cells, PdfHtmlTextBlock like)
    {
        var lines = new List<PdfHtmlTextLine>(cells.Count);
        foreach (List<PdfHtmlTextWord> w in cells)
        {
            lines.Add(new PdfHtmlTextLine(w, Bounds(w), PdfTextDirection.LeftToRight, false));
        }

        return new PdfHtmlTextBlock(lines, Bounds(lines.Select(static l => l.Bounds)), like.Role, false) { Kind = like.Kind };
    }

    private static bool TryRows(List<(object Item, int Order)> items, int start, int minRows, out int end, out double gutter, out List<List<PdfHtmlTextWord>> left, out List<List<PdfHtmlTextWord>> right)
    {
        end = start;
        gutter = 0;
        left = [];
        right = [];
        var rows = new List<List<List<PdfHtmlTextWord>>>();
        PdfHtmlTextLine? prev = null;
        int k = start;
        for (; k < items.Count; k++)
        {
            if (items[k].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 })
            {
                break;
            }

            var block = (PdfHtmlTextBlock)items[k].Item;
            if (k > start && block.Role != ((PdfHtmlTextBlock)items[start].Item).Role)
            {
                break;
            }

            bool ok = true;
            var added = new List<List<List<PdfHtmlTextWord>>>();
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                if (line.IsVertical || line.Direction != PdfTextDirection.LeftToRight || line.Words.Count < 2)
                {
                    ok = false;
                    break;
                }

                List<List<PdfHtmlTextWord>> cells = CellsOf(line);
                double size = Math.Max(cells[0][0].FontSize, 1);
                if (cells.Count != 2 || cells[0].Count < 2 || cells[1].Count < 2 || prev is not null && (prev.Bounds.Bottom - line.Bounds.Top > size * 1.3 || line.Bounds.Top > prev.Bounds.Bottom + size * 0.3)
                    || added.Count + rows.Count > 0 && !Aligned((rows.Count > 0 ? rows[^1] : added[^1]), cells))
                {
                    ok = false;
                    break;
                }

                added.Add(cells);
                prev = line;
            }

            if (!ok)
            {
                break;
            }

            rows.AddRange(added);
        }

        if (rows.Count < minRows)
        {
            return false;
        }

        // Running text in both columns: wrapped lines rarely end a sentence, entries and label-value rows always do or hold numbers.
        int openLeft = 0;
        int openRight = 0;
        double leftEdge = double.MinValue;
        foreach (List<List<PdfHtmlTextWord>> row in rows)
        {
            openLeft += EndsTerminal(row[0][^1].Text) ? 0 : 1;
            openRight += EndsTerminal(row[1][^1].Text) ? 0 : 1;
            leftEdge = Math.Max(leftEdge, row[0].Max(static w => w.Bounds.Right));
        }

        if (openLeft * 5 < rows.Count || openRight * 5 < rows.Count || rows.Any(static r => r[0].Count + r[1].Count < 5) || HasNumberColumn(rows, 0, rows.Count, 2))
        {
            return false;
        }

        end = k;
        gutter = leftEdge;
        foreach (List<List<PdfHtmlTextWord>> row in rows)
        {
            left.Add(row[0]);
            right.Add(row[1]);
        }

        return true;
    }

    /// <summary>
    /// A running head or foot that the text layer kept in one block with the text under it (or over it) is cut off as a block of its own when the document's
    /// sample shows it repeating in the band of the page, so it is page furniture and not the first line of a paragraph or a note.
    /// </summary>
    private List<(object Item, int Order)> SplitFurnitureLines(List<(object Item, int Order)> items, PdfRectangle page, bool turned)
    {
        if (_p.Stats.Furniture.Count == 0)
        {
            return items;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Item is not PdfHtmlTextBlock { IsTable: false, Role: PdfTextRole.Body, Lines.Count: > 3 } b)
            {
                continue;
            }

            foreach ((PdfHtmlTextBlock mini, bool head) in TextStats.EdgeLines(b))
            {
                if (TextStats.FurnitureKey(mini, page, turned) is not { } key || !_p.Stats.Furniture.Contains(key))
                {
                    continue;
                }

                int n = b.Lines.Count;
                List<PdfHtmlTextLine> rest = head ? [.. b.Lines.Skip(1)] : [.. b.Lines.Take(n - 1)];
                var restBlock = new PdfHtmlTextBlock(rest, Bounds(rest.Select(static x => x.Bounds)), PdfTextRole.Body, false) { Kind = b.Kind };
                int order = items[i].Order;
                items[i] = head ? (mini, order) : (restBlock, order);
                items.Insert(i + 1, head ? (restBlock, order) : (mini, order));
                break;
            }
        }

        return items;
    }

    /// <summary>
    /// Lines the text layer cut where the page's columns are cut, although they run across both (a caption under two columns): two blocks of at least two
    /// lines whose every line has a partner on the same baseline that starts where it ends, within half a text height, are one block of whole lines. The
    /// right half's first word is set against the left half's last when the two touch (the cut split a word), else after a space.
    /// </summary>
    private static List<(object Item, int Order)> JoinCutLines(List<(object Item, int Order)> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: >= 2 } a)
            {
                continue;
            }

            for (int j = 0; j < items.Count; j++)
            {
                if (j == i || items[j].Item is not PdfHtmlTextBlock { IsTable: false } b || b.Lines.Count != a.Lines.Count || b.Role != a.Role || b.Bounds.Left < a.Bounds.Left)
                {
                    continue;
                }

                var lines = new List<PdfHtmlTextLine>(a.Lines.Count);
                bool all = true;
                foreach (PdfHtmlTextLine la in a.Lines)
                {
                    PdfHtmlTextLine? partner = null;
                    bool joint = false;
                    foreach (PdfHtmlTextLine lb in b.Lines)
                    {
                        double h = Math.Max(1, Math.Min(la.Bounds.Top - la.Bounds.Bottom, lb.Bounds.Top - lb.Bounds.Bottom));
                        double gap = lb.Bounds.Left - la.Bounds.Right;
                        if (!la.IsVertical && !lb.IsVertical && la.Direction == PdfTextDirection.LeftToRight && lb.Direction == PdfTextDirection.LeftToRight && la.Words.Count > 0 && lb.Words.Count > 0
                            && Math.Abs(la.Bounds.Bottom - lb.Bounds.Bottom) < h * 0.3 && gap >= -h * 0.3 && gap <= h * 0.5)
                        {
                            partner = lb;
                            joint = gap < h * 0.12;
                            break;
                        }
                    }

                    if (partner is null)
                    {
                        all = false;
                        break;
                    }

                    PdfHtmlTextWord first = partner.Words[0];
                    var words = new List<PdfHtmlTextWord>(la.Words.Count + partner.Words.Count);
                    words.AddRange(la.Words);
                    words.Add(new PdfHtmlTextWord(first.Text, first.Bounds, first.FontSize, first.IsVisible)
                    {
                        IsBold = first.IsBold,
                        IsItalic = first.IsItalic,
                        FontName = first.FontName,
                        MarkedContentId = first.MarkedContentId,
                        NoSpaceBefore = joint,
                        Turn = first.Turn,
                        FillColor = first.FillColor,
                    });
                    words.AddRange(partner.Words.Skip(1));
                    lines.Add(new PdfHtmlTextLine(words, Union(la.Bounds, partner.Bounds), la.Direction, false));
                }

                if (!all)
                {
                    continue;
                }

                // Text across both columns is read after both, where its second half stood.
                var merged = new PdfHtmlTextBlock(lines, Union(a.Bounds, b.Bounds), a.Role, false) { Kind = a.Kind };
                if (j > i)
                {
                    items[j] = (merged, items[j].Order);
                    items.RemoveAt(i);
                }
                else
                {
                    items[i] = (merged, items[i].Order);
                    items.RemoveAt(j);
                }

                i--;
                break;
            }
        }

        return items;
    }

    /// <summary>
    /// A column of bullets that the text layer holds as a block of its own (every line one bullet character), with the text blocks standing right of it on the
    /// same baselines, is put back in front of that text: each bullet opens the line level with it, so the block reads as a list. A block that goes on
    /// directly under the text, at its left edge and with no bullet of its own, finishes the last item.
    /// </summary>
    private static List<(object Item, int Order)> JoinBulletColumns(List<(object Item, int Order)> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 } bb || !bb.Lines.All(static l => !l.IsVertical && l.Direction == PdfTextDirection.LeftToRight && l.Words.Count == 1
                && l.Words[0].Text.Length == 1 && IsBulletChar(l.Words[0].Text[0])))
            {
                continue;
            }

            int best = -1;
            for (int j = 0; j < items.Count && best < 0; j++)
            {
                if (j == i || items[j].Item is not PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 } tb)
                {
                    continue;
                }

                bool all = true;
                foreach (PdfHtmlTextLine bl in bb.Lines)
                {
                    all &= tb.Lines.Any(tl => Level(bl, tl));
                }

                if (all)
                {
                    best = j;
                }
            }

            if (best < 0)
            {
                continue;
            }

            var text = (PdfHtmlTextBlock)items[best].Item;
            var lines = new List<PdfHtmlTextLine>(text.Lines.Count);
            var used = new bool[bb.Lines.Count];
            foreach (PdfHtmlTextLine tl in text.Lines)
            {
                int k = -1;
                for (int b = 0; b < bb.Lines.Count; b++)
                {
                    if (!used[b] && Level(bb.Lines[b], tl))
                    {
                        k = b;
                        break;
                    }
                }

                if (k < 0)
                {
                    lines.Add(tl);
                    continue;
                }

                used[k] = true;
                var words = new List<PdfHtmlTextWord>(tl.Words.Count + 1) { bb.Lines[k].Words[0] };
                words.AddRange(tl.Words);
                lines.Add(new PdfHtmlTextLine(words, Union(bb.Lines[k].Bounds, tl.Bounds), tl.Direction, false));
            }

            PdfRectangle bounds = Union(bb.Bounds, text.Bounds);
            int drop = i;
            // The block that goes on right under the last item, at the text's left edge, is the end of that item.
            if (best + 1 < items.Count && items[best + 1].Item is PdfHtmlTextBlock { IsTable: false, Lines.Count: > 0 } next && lines.Count > 0 && next.Lines[0].Words.Count > 0)
            {
                PdfHtmlTextLine last = text.Lines[^1];
                PdfHtmlTextLine nl = next.Lines[0];
                double size = Math.Max(1, nl.Bounds.Top - nl.Bounds.Bottom);
                if (!nl.IsVertical && Math.Abs(nl.Bounds.Left - text.Lines[0].Bounds.Left) < size * 0.6 && last.Bounds.Bottom - nl.Bounds.Top is var gap && gap > -size * 0.3 && gap < size * 0.8
                    && next.Lines.All(l => l.Words.Count > 0 && !IsBulletChar(l.Words[0].Text[0])) && next.Role == text.Role)
                {
                    lines.AddRange(next.Lines);
                    bounds = Union(bounds, next.Bounds);
                    items.RemoveAt(best + 1);
                }
            }

            items[best] = (new PdfHtmlTextBlock(lines, bounds, text.Role, false) { Kind = text.Kind }, items[best].Order);
            items.RemoveAt(drop);
            i--;
        }

        return items;

        // The text line starts right of the bullet, within a few text heights, and the two overlap in height.
        static bool Level(PdfHtmlTextLine bullet, PdfHtmlTextLine line)
        {
            if (line.IsVertical || line.Direction != PdfTextDirection.LeftToRight || line.Words.Count == 0)
            {
                return false;
            }

            double h = Math.Max(bullet.Bounds.Top - bullet.Bounds.Bottom, line.Bounds.Top - line.Bounds.Bottom);
            double gap = line.Bounds.Left - bullet.Bounds.Right;
            double overlap = Math.Min(bullet.Bounds.Top, line.Bounds.Top) - Math.Max(bullet.Bounds.Bottom, line.Bounds.Bottom);
            return gap >= -1 && gap <= h * 3.2 && overlap >= 0.5 * Math.Min(bullet.Bounds.Top - bullet.Bounds.Bottom, line.Bounds.Top - line.Bounds.Bottom);
        }
    }

    /// <summary>
    /// A line that holds a bullet far to the right of its other words (a chart's title and, in the next column of the slide, the first bullet of a list on
    /// the same baseline) is two lines: the words before the gap and the bullet with what follows it.
    /// </summary>
    private static List<PdfHtmlTextLine> SplitAtBullets(List<PdfHtmlTextLine> lines)
    {
        List<PdfHtmlTextLine>? result = null;
        for (int i = 0; i < lines.Count; i++)
        {
            PdfHtmlTextLine l = lines[i];
            int cut = -1;
            if (!l.IsVertical && l.Direction == PdfTextDirection.LeftToRight)
            {
                for (int w = 1; w < l.Words.Count && cut < 0; w++)
                {
                    PdfHtmlTextWord word = l.Words[w];
                    double size = Math.Max(word.FontSize, 1);
                    if (word.Text.Length > 0 && IsBulletChar(word.Text[0])
                        && word.Bounds.Left - l.Words[w - 1].Bounds.Right >= size * 2.5)
                    {
                        cut = w;
                    }
                }
            }

            if (cut < 0)
            {
                result?.Add(l);
                continue;
            }

            result ??= [.. lines.Take(i)];
            var left = new List<PdfHtmlTextWord>(l.Words.Take(cut));
            var right = new List<PdfHtmlTextWord>(l.Words.Skip(cut));
            result.Add(new PdfHtmlTextLine(left, Bounds(left), l.Direction, false));
            result.Add(new PdfHtmlTextLine(right, Bounds(right), l.Direction, false));
        }

        return result ?? lines;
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

            if (!IsSlidePage() && im.Image.Stream?.Reference is { } rf && c.Document.Facts.IsRepeatedImage(rf.Number))
            {
                // The same picture on most pages of a document is its letterhead, banner or badge: shown, but not a figure of the text. (A slide deck repeats the
                // pictures of its master on every slide; those are left as figures, as the producers of such decks tag them.)
                var decor = new SNode("div");
                decor.Set("class", "decoration").Set("aria-hidden", "true");
                decor.Kids.Add(fig);
                _flow.Insert(InsertIndex(im.Bounds), new Flow(decor, im.Bounds));
                continue;
            }

            int at = CaptionAnchor(im.Bounds) is var ca1 and >= 0 ? ca1 : InsertIndex(im.Bounds);
            _flow.Insert(at, new Flow(fig, im.Bounds));
            AttachCaption(at);
        }

        foreach (FigureRegion g in _figures)
        {
            int at = CaptionAnchor(g.Bounds) is var ca2 and >= 0 ? ca2 : InsertIndex(g.Bounds);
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
    /// <summary>
    /// Where a picture goes when a caption stands right under or over it, across the picture's width: next to that caption, wherever the page's reading order
    /// put the caption (a caption in a column beside the text it is level with is read after that text), so that it can be attached; -1 when there is none.
    /// </summary>
    private int CaptionAnchor(PdfRectangle b)
    {
        for (int j = 0; j < _flow.Count; j++)
        {
            Flow cand = _flow[j];
            if (cand.Node.Tag != "p" || cand.Node.Runs is not { Count: > 0 } runs || !CaptionLike(RunBuilder.PlainText(runs)))
            {
                continue;
            }

            double overlap = Math.Min(cand.Bounds.Right, b.Right) - Math.Max(cand.Bounds.Left, b.Left);
            // The caption mostly lies under the picture, or the picture lies within the caption's width (a caption set wider than a small picture).
            double captionWidth = cand.Bounds.Right - cand.Bounds.Left;
            double pictureWidth = b.Right - b.Left;
            if ((overlap < captionWidth * 0.6 && overlap < pictureWidth * 0.9) || overlap < pictureWidth * 0.3)
            {
                continue;
            }

            double below = b.Bottom - cand.Bounds.Top;
            double above = cand.Bounds.Bottom - b.Top;
            if (below >= -Body * 0.5 && below <= Body * 3)
            {
                return j;
            }

            if (above >= -Body * 0.5 && above <= Body * 3)
            {
                return j + 1;
            }
        }

        return -1;
    }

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
