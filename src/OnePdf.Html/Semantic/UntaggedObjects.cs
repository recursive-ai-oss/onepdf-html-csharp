using OnePdf.Text;

namespace OnePdf.Html;

// Joining, placing and attaching: what happens to the nodes of a page once its blocks are turned into paragraphs, lists and notes.
internal sealed partial class UntaggedBuilder
{
    /// <summary>Whether paragraph <paramref name="b"/> goes on where <paramref name="a"/> stopped (a column or page break cut a sentence).</summary>
    internal static bool Continues(SNode a, SNode b)
    {
        if (a.Tag != "p" || b.Tag != "p" || a.Runs is not { Count: > 0 } || b.Runs is not { Count: > 0 })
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

    private void MergeLists()
    {
        for (int i = 0; i + 1 < _flow.Count;)
        {
            Flow a = _flow[i];
            Flow b = _flow[i + 1];
            if (ContinuesList(a.Node, b.Node) && a.Bounds.Bottom - b.Bounds.Top < Body * 2.5)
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
                double lines = Math.Max(1, (f.Bounds.Top - f.Bounds.Bottom) / (f.Node.Size * 1.1));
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
            bool tight = a.Node.OpenEnd && a.Bounds.Bottom - b.Bounds.Top is var gap && gap > -a.Node.Size * 0.3 && gap < a.Node.Size * 0.5
                && Math.Abs(a.Node.Left - b.Node.Left) < a.Node.Size * 0.6 && b.Node.Runs is { Count: > 0 } && SameLook(a.Node, b.Node);
            if (a.Node.Tag == "p" && b.Node.Tag == "p" && (Continues(a.Node, b.Node) && b.Node.LowerStart || tight))
            {
                RunBuilder.Append(a.Node.Runs!, b.Node.Runs!);
                a.Node.OpenEnd = b.Node.OpenEnd;
                a.Node.FullEnd = b.Node.FullEnd;
                a.Bounds = Union(a.Bounds, b.Bounds);
                _flow.RemoveAt(i + 1);
                continue;
            }

            i++;
        }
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
