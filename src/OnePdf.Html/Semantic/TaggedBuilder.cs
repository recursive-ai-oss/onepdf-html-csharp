using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>Identifies the text a container holds directly, so that text on neighbouring pages is joined like an element's own.</summary>
internal readonly record struct ImplicitKey(TagNode Node);

/// <summary>
/// Builds the page model of a tagged page from its structure tree: elements map to HTML elements by their standard type (the role map applied), text comes
/// from the marked content each element owns, and images come from the content they are drawn in. Reading order is the tree's.
/// </summary>
internal sealed class TaggedBuilder
{
    private const int MaxDepth = 64;

    private readonly SemanticPageContext _p;
    private readonly PageObjects _objects;
    private readonly IReadOnlyList<TagEvent> _events;
    private readonly Dictionary<int, List<(PdfHtmlTextWord Word, PdfHtmlTextLine Line)>> _words = [];
    private readonly Dictionary<int, List<PageImage>> _images = [];
    private readonly Dictionary<SNode, RunBuilder> _builders = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SNode, (PdfRectangle Bounds, PdfHtmlTextLine Line)> _lastWord = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfHtmlTextLine, int> _lineIds = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _done = [];
    private readonly Dictionary<PdfHtmlTextLine, int> _lineBlock = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PageImage> _usedImages = new(ReferenceEqualityComparer.Instance);
    private readonly List<Frame> _frames = [];
    private readonly SNode _root = new("");

    private sealed class Frame
    {
        internal TagNode Node = null!;
        internal string Std = string.Empty;
        internal SNode? Sn;
        internal bool IsText;
        internal bool IsInline;
        internal bool Drop;
        internal bool Bold;
        internal bool Italic;
        internal bool Code;
        internal string? Lang;
        internal string? ParentLang;
        internal string? Label;
        internal bool ActualDone;
        internal bool DropText;

        /// <summary>For a figure: the area its vector paths cover (output space), or null.</summary>
        internal PdfRectangle? Vector;

        /// <summary>For a figure: some marked content of it is on the page, whatever it draws.</summary>
        internal bool HasContent;
    }

    private TaggedBuilder(SemanticPageContext context, PageObjects objects, TagIndex tags)
    {
        _p = context;
        _objects = objects;
        _events = tags.Events(context.Analysis.PageIndex);
    }

    /// <summary>
    /// The share (0 to 1) of the page's visible characters that belong to marked content the structure tree gives the page. A page the tree misses
    /// altogether (untagged pages in a half-tagged file, a tree for other content) has none and is built from its layout; on any other page the tree
    /// decides what it covers and <see cref="UntaggedBuilder"/> reads the rest, as OnePDF's own extraction falls back.
    /// </summary>
    internal static double Coverage(PdfHtmlPageAnalysis analysis, TagIndex tags)
    {
        if (analysis.Text.Origin != PdfHtmlTextOrigin.TextLayer || !tags.HasPage(analysis.PageIndex))
        {
            return 0;
        }

        HashSet<int> mcids = tags.Mcids(analysis.PageIndex);
        long total = 0;
        long covered = 0;
        foreach (PdfHtmlTextBlock b in analysis.Text.Blocks)
        {
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                foreach (PdfHtmlTextWord w in l.Words)
                {
                    if (!w.IsVisible || w.Text.Length == 0)
                    {
                        continue;
                    }

                    total += w.Text.Length;
                    if (w.MarkedContentId >= 0 && mcids.Contains(w.MarkedContentId))
                    {
                        covered += w.Text.Length;
                    }
                }
            }
        }

        return total == 0 ? 0 : (double)covered / total;
    }

    /// <summary>
    /// The lines of the page the tree does not cover (a line is left out when at least half of its visible characters are in tagged content), grouped
    /// into blocks as the text layer has them, each with the block's index in the page's reading order.
    /// </summary>
    internal static List<PdfHtmlTextBlock> Leftover(PdfHtmlPageAnalysis analysis, TagIndex tags, PageObjects objects, out List<int> orders)
    {
        HashSet<int> mcids = tags.Mcids(analysis.PageIndex);
        var result = new List<PdfHtmlTextBlock>();
        orders = [];
        IReadOnlyList<PdfHtmlTextBlock> blocks = analysis.Text.Blocks;
        for (int bi = 0; bi < blocks.Count; bi++)
        {
            PdfHtmlTextBlock b = blocks[bi];
            var lines = new List<PdfHtmlTextLine>();
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                int total = 0;
                int tagged = 0;
                foreach (PdfHtmlTextWord w in l.Words)
                {
                    if (!w.IsVisible || w.Text.Length == 0)
                    {
                        continue;
                    }

                    // What the producer marked as an artifact is not content, so it is no leftover either.
                    if (w.MarkedContentId < 0 && objects.IsArtifactWord(w.Bounds))
                    {
                        continue;
                    }

                    total += w.Text.Length;
                    if (w.MarkedContentId >= 0 && mcids.Contains(w.MarkedContentId))
                    {
                        tagged += w.Text.Length;
                    }
                }

                if (total > 0 && tagged * 2 < total)
                {
                    lines.Add(l);
                }
            }

            if (lines.Count == 0)
            {
                continue;
            }

            PdfRectangle bounds = lines.Count == b.Lines.Count ? b.Bounds : new PdfRectangle(lines.Min(static l => l.Bounds.Left), lines.Min(static l => l.Bounds.Bottom), lines.Max(static l => l.Bounds.Right), lines.Max(static l => l.Bounds.Top));
            result.Add(new PdfHtmlTextBlock(lines, bounds, b.Role, b.IsTable));
            orders.Add(bi);
        }

        return result;
    }

    internal static SPage Build(SemanticPageContext context, PageObjects objects, TagIndex tags)
    {
        var b = new TaggedBuilder(context, objects, tags);
        return b.Run();
    }

    private SPage Run()
    {
        EmitContext c = _p.Context;
        IReadOnlyList<PdfHtmlTextBlock> allBlocks = _p.Analysis.Text.Blocks;
        for (int bi = 0; bi < allBlocks.Count; bi++)
        {
            PdfHtmlTextBlock block = allBlocks[bi];
            foreach (PdfHtmlTextLine line in block.Lines)
            {
                _lineBlock[line] = bi;
                foreach (PdfHtmlTextWord w in line.Words)
                {
                    if (w.MarkedContentId < 0)
                    {
                        continue;
                    }

                    if (!_words.TryGetValue(w.MarkedContentId, out List<(PdfHtmlTextWord, PdfHtmlTextLine)>? list))
                    {
                        _words[w.MarkedContentId] = list = [];
                    }

                    list.Add((w, line));
                }
            }
        }

        foreach (PageImage im in _objects.Images)
        {
            if (im.Mcid < 0)
            {
                continue;
            }

            if (!_images.TryGetValue(im.Mcid, out List<PageImage>? list))
            {
                _images[im.Mcid] = list = [];
            }

            list.Add(im);
        }

        foreach (TagEvent e in _events)
        {
            c.CancellationToken.ThrowIfCancellationRequested();
            switch (e.Kind)
            {
                case TagEventKind.Enter:
                    Enter(e.Node);
                    break;
                case TagEventKind.Leave:
                    Leave();
                    break;
                default:
                    Content(e.Mcid);
                    break;
            }
        }

        while (_frames.Count > 0)
        {
            Leave();
        }

        var page = new SPage();
        Finish(_root, 0);
        page.Blocks.AddRange(_root.Kids);
        AddObjects(page);
        _p.ReportUnplacedLinks();

        return page;
    }

    // ------------------------------------------------------------------ elements

    private Frame? ParentBlock()
    {
        for (int i = _frames.Count - 1; i >= 0; i--)
        {
            if (_frames[i].Sn is not null)
            {
                return _frames[i];
            }
        }

        return null;
    }

    private bool InsideTextBlock()
    {
        Frame? f = ParentBlock();
        return f is not null && f.IsText;
    }

    private static string StdOf(TagNode n)
    {
        string t = n.Standard ?? n.Type;
        // ISO 32000-2 14.8.4.7: FENote is the footnote and endnote element of PDF 2.0; Note is its PDF 1.7 form.
        return t.Length == 0 ? "NonStruct" : t == "FENote" ? "Note" : t;
    }

    private void Enter(TagNode node)
    {
        string std = StdOf(node);
        Frame? parent = _frames.Count > 0 ? _frames[^1] : null;
        var f = new Frame { Node = node, Std = std, Lang = SafeLang(node.Lang) ?? parent?.Lang ?? SafeLang(_p.Context.Document.Document.Language) };
        f.ParentLang = parent?.Lang ?? SafeLang(_p.Context.Document.Document.Language);
        if (parent is not null)
        {
            f.Bold = parent.Bold;
            f.Italic = parent.Italic;
            f.Code = parent.Code;
            f.Drop = parent.Drop;
            f.DropText = parent.DropText;
        }

        if (std == "Artifact")
        {
            f.Drop = true;
            _frames.Add(f);
            return;
        }

        Frame? block = ParentBlock();
        SNode host = block?.Sn ?? _root;
        bool deep = _frames.Count >= MaxDepth;
        switch (std)
        {
            case "Lbl" when block is { Std: "LI" }:
                f.Drop = true;
                f.Label = string.Empty;
                break;
            case "Span" or "Link" or "Reference" or "Em" or "Strong" or "Quote" or "Code" or "Sub" or "Sup" or "Ruby" or "RB" or "RT" or "RP" or "Warichu" or "WT" or "WP" or "Lbl" or "Annot" or "Formula" or "NonStruct" or "P" or "H" or "H1" or "H2" or "H3" or "H4" or "H5" or "H6" or "Caption" or "BibEntry" or "TOCI" or "Title" when block is { IsText: true }:
                f.IsInline = true;
                if (std == "Strong")
                {
                    f.Bold = true;
                }
                else if (std == "Em")
                {
                    f.Italic = true;
                }
                else if (std == "Code")
                {
                    f.Code = true;
                }

                break;
            case "Span" or "Link" or "Reference" or "Em" or "Strong" or "Quote" or "Code" or "Sub" or "Sup" or "Lbl" or "Annot" or "Ruby" or "RB" or "RT" or "RP" or "Warichu" or "WT" or "WP" or "NonStruct":
                // Inline content that sits straight in a container: its text goes into an implicit paragraph of that container.
                f.IsInline = true;
                f.Bold = std == "Strong" || f.Bold;
                f.Italic = std == "Em" || f.Italic;
                f.Code = std == "Code" || f.Code;
                break;
            default:
                bool text = false;
                SNode? figure = std == "Caption" && block?.Std is not ("Table" or "Figure") && !deep ? LastFigure(host) : null;
                if (figure is not null)
                {
                    // A caption that follows its figure as a sibling belongs in it; captions the producer cut into lines share one figcaption.
                    SNode? cap = figure.Kids.Count > 0 && figure.Kids[^1].Tag == "figcaption" ? figure.Kids[^1] : null;
                    if (cap is null)
                    {
                        cap = new SNode("figcaption");
                        figure.Kids.Add(cap);
                    }

                    f.Sn = cap;
                    f.IsText = true;
                    break;
                }

                f.Sn = deep ? new SNode(string.Empty) : MakeNode(node, std, block, f, out text);
                f.IsText = !deep && text;
                f.Sn.Key = node;
                host.Kids.Add(f.Sn);
                break;
        }

        _frames.Add(f);
    }

    /// <summary>The figure that ends a container, looking through the wrappers a producer puts around it, or null.</summary>
    private static SNode? LastFigure(SNode host)
    {
        SNode? n = host.Kids.Count > 0 ? host.Kids[^1] : null;
        for (int i = 0; n is not null && i < 8; i++)
        {
            if (n.Tag == "figure")
            {
                return n;
            }

            if (n.Runs is { Count: > 0 } || n.Kids.Count == 0)
            {
                return null;
            }

            n = n.Kids[^1];
        }

        return null;
    }

    private SNode MakeNode(TagNode node, string std, Frame? parent, Frame f, out bool text)
    {
        text = false;
        SNode n;
        switch (std)
        {
            case "P" or "BibEntry" or "TOCI" or "Title":
                text = true;
                n = new SNode(std == "Title" ? "h1" : "p");
                if (std == "TOCI")
                {
                    n.Set("class", "toci");
                }

                break;
            case "H" or "H1" or "H2" or "H3" or "H4" or "H5" or "H6":
                text = true;
                n = new SNode("h" + RunBuilder.Num(HeadingLevel(std)));
                break;
            case "Caption":
                text = true;
                n = new SNode(parent?.Std == "Table" ? "caption" : parent?.Std == "Figure" ? "figcaption" : "p");
                if (n.Tag == "p")
                {
                    n.Set("class", "caption");
                }

                break;
            case "Formula":
                text = true;
                n = new SNode("div");
                n.Set("role", "math");
                if (!string.IsNullOrWhiteSpace(node.Alt))
                {
                    n.Set("aria-label", node.Alt);
                }

                break;
            case "Sect" or "Section":
                n = new SNode("section");
                break;
            case "Art":
                n = new SNode("article");
                break;
            case "Div" or "Part" or "Index" or "Form" or "Private":
                n = new SNode("div");
                break;
            case "BlockQuote":
                n = new SNode("blockquote");
                break;
            case "TOC":
                n = new SNode("nav");
                n.Set("role", "doc-toc");
                break;
            case "L":
                n = new SNode("ul");
                break;
            case "LI":
                n = new SNode("li");
                break;
            case "LBody" or "Document" or "NonStruct" or "DocumentFragment":
                n = new SNode(string.Empty);
                break;
            case "Table":
                n = new SNode("table");
                break;
            case "THead":
                n = new SNode("thead");
                break;
            case "TBody":
                n = new SNode("tbody");
                break;
            case "TFoot":
                n = new SNode("tfoot");
                break;
            case "TR":
                n = new SNode("tr");
                break;
            case "TH" or "TD":
                n = new SNode(std == "TH" ? "th" : "td");
                if (node.ColSpan > 1)
                {
                    n.Set("colspan", RunBuilder.Num(node.ColSpan));
                }

                if (node.RowSpan > 1)
                {
                    n.Set("rowspan", RunBuilder.Num(node.RowSpan));
                }

                if (std == "TH" && node.Scope is { } scope)
                {
                    string? v = scope.ToUpperInvariant() switch { "ROW" => "row", "COLUMN" => "col", "BOTH" => "colgroup", _ => null };
                    if (v is not null && v != "colgroup")
                    {
                        n.Set("scope", v);
                    }
                }

                break;
            case "Figure":
                n = new SNode("figure");
                break;
            case "Note":
                n = new SNode("aside");
                n.Set("role", "doc-footnote");
                break;
            default:
                // A custom type the role map does not resolve: a block when it stands among blocks, so its content is not lost.
                n = new SNode("div");
                text = true;
                break;
        }

        if (n.Tag.Length > 0 && f.Lang is { } lang && !string.Equals(lang, f.ParentLang, StringComparison.OrdinalIgnoreCase))
        {
            n.Set("lang", lang);
        }

        f.DropText = std == "Figure" && !string.IsNullOrWhiteSpace(node.Alt) || f.DropText;
        return n;
    }

    private static string? SafeLang(string? l) => DocumentShellBuilder.SafeLang(l);

    private int HeadingLevel(string std)
    {
        if (std.Length == 2)
        {
            return std[1] - '0';
        }

        // An unnumbered heading takes its level from how many sections enclose it.
        int depth = 1;
        foreach (Frame f in _frames)
        {
            if (f.Std is "Sect" or "Section" or "Art" or "Part")
            {
                depth++;
            }
        }

        return Math.Min(depth, 6);
    }

    private void Leave()
    {
        if (_frames.Count == 0)
        {
            return;
        }

        Frame f = _frames[^1];
        _frames.RemoveAt(_frames.Count - 1);
        if (f.Sn is null)
        {
            return;
        }

        switch (f.Std)
        {
            case "L":
                SetListKind(f);
                break;
            case "Table":
                MoveCaptionFirst(f.Sn);
                break;
            case "Figure":
                FinishFigure(f);
                break;
        }
    }

    private static void SetListKind(Frame f)
    {
        SNode list = f.Sn!;
        string? numbering = f.Node.ListNumbering;
        string label = f.Label ?? string.Empty;
        bool ordered = false;
        string? type = null;
        switch (numbering)
        {
            case "Decimal":
                ordered = true;
                break;
            case "UpperRoman":
                ordered = true;
                type = "I";
                break;
            case "LowerRoman":
                ordered = true;
                type = "i";
                break;
            case "UpperAlpha":
                ordered = true;
                type = "A";
                break;
            case "LowerAlpha":
                ordered = true;
                type = "a";
                break;
            case "Disc" or "Circle" or "Square" or "None":
                break;
            default:
                // No stated numbering: a label that is a number (or a letter) with a full stop or bracket means an ordered list.
                string core = label.Trim().Trim('(', ')', '.', ':', '[', ']');
                if (core.Length is >= 1 and <= 4 && core.All(char.IsAsciiDigit))
                {
                    ordered = true;
                    if (int.TryParse(core, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) && n != 1)
                    {
                        list.Set("start", RunBuilder.Num(n));
                    }
                }

                break;
        }

        if (ordered)
        {
            list.Tag = "ol";
            if (type is not null)
            {
                list.Set("type", type);
            }
        }
    }

    private static void MoveCaptionFirst(SNode table)
    {
        int i = table.Kids.FindIndex(static k => k.Tag == "caption");
        if (i > 0)
        {
            SNode cap = table.Kids[i];
            table.Kids.RemoveAt(i);
            table.Kids.Insert(0, cap);
        }
    }

    private void FinishFigure(Frame f)
    {
        SNode fig = f.Sn!;
        if (f.Vector is { } where)
        {
            // A figure has no text to say where it stands in the reading order: it goes after the last text block that lies above it and shares some of its width.
            int after = BlockAbove(where);
            if (after >= 0)
            {
                if (fig.Order < 0)
                {
                    fig.Order = after + 1;
                }

                foreach (Frame anc in _frames)
                {
                    if (anc.Sn is { } up && (up.Order < 0 || after + 1 < up.Order))
                    {
                        up.Order = after + 1;
                    }
                }
            }
        }

        string? alt = !string.IsNullOrWhiteSpace(f.Node.Alt) ? f.Node.Alt : f.Node.ActualText;
        SNode? img = fig.Kids.Find(static k => k.Tag == "img");
        if (img is not null)
        {
            if (alt is not null)
            {
                img.Set("alt", alt);
            }
        }
        else if (f.Vector is { } area && CutFigure(fig, area, alt))
        {
            // A drawing made of paths: its area is cut from the page picture.
        }
        else if (alt is null && f.HasContent)
        {
            // Something is drawn that is neither a picture nor paths we can cut out (a shading, say): the figure stays, empty, so the reader still meets it.
            fig.Set("class", "figure-empty");
        }
        else if (alt is not null)
        {
            // No picture to show (a drawing made of paths): the figure is still there for a reader, with its description.
            fig.Set("role", "img").Set("aria-label", alt);
        }
    }

    private int BlockAbove(PdfRectangle area)
    {
        IReadOnlyList<PdfHtmlTextBlock> blocks = _p.Analysis.Text.Blocks;
        int best = -1;
        for (int i = 0; i < blocks.Count; i++)
        {
            PdfRectangle b = blocks[i].Bounds;
            if (b.Bottom >= area.Top - 1 && b.Right > area.Left && b.Left < area.Right)
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>Writes the page picture of a vector figure's area as the figure's image. False when the area is too small or too much of the page, or the page cannot be drawn.</summary>
    private bool CutFigure(SNode fig, PdfRectangle area, string? alt)
    {
        EmitContext c = _p.Context;
        PdfHtmlPageAnalysis a = c.Analysis;
        double w = area.Right - area.Left;
        double h = area.Top - area.Bottom;
        if (w < 24 || h < 24 || w * h > a.Width * a.Height * 0.85)
        {
            return false;
        }

        try
        {
            if (!_rasterTried)
            {
                _rasterTried = true;
                _rasterDpi = PageRasterizer.FitDpi(c.Options.RasterDpi, a.Width, a.Height, c.Options.MaxRasterPixels);
                _raster = c.Document.RenderPage(a.PageIndex, _rasterDpi, c.CancellationToken);
            }
        }
        catch (OneImage.ImageException ex)
        {
            c.Report(PdfSeverity.Error, "raster-failed", "the page picture could not be drawn: " + ex.Message);
        }

        if (_raster is null)
        {
            return false;
        }

        SNode? img = SemanticImages.RegionImage(c, _raster, _rasterDpi, area, a.Height, alt);
        if (img is null)
        {
            return false;
        }

        fig.Kids.Add(img);
        return true;
    }

    private bool _rasterTried;
    private double _rasterDpi;
    private OneImage.Image? _raster;

    // ------------------------------------------------------------------ content

    private readonly List<(SNode Host, SNode Image)> _deferred = [];

    private void Content(int mcid)
    {
        ContentCore(mcid);

        // A picture in a line comes after the words of the same marked content, which is where it was drawn in the common case of text then picture.
        foreach ((SNode host, SNode img) in _deferred)
        {
            host.Runs ??= [];
            if (!_builders.ContainsKey(host))
            {
                _builders[host] = new RunBuilder(host.Runs);
            }

            host.Runs.Add(new SRun { Inline = img, SpaceBefore = host.Runs.Count > 0 });
        }

        _deferred.Clear();
    }

    private void ContentCore(int mcid)
    {
        if (_frames.Count == 0 || !_done.Add(mcid))
        {
            return;
        }

        foreach (Frame fr in _frames)
        {
            if (fr.Drop)
            {
                if (fr.Label is not null)
                {
                    CollectLabel(mcid);
                }

                return;
            }
        }

        {
            Frame? vf = _frames.FindLast(static f => f.Std == "Figure");
            if (vf is not null)
            {
                vf.HasContent = true;
            }

            if (vf is not null && _objects.PathBounds.TryGetValue(mcid, out PdfRectangle pb))
            {
                vf.Vector = vf.Vector is { } o
                    ? new PdfRectangle(Math.Min(o.Left, pb.Left), Math.Min(o.Bottom, pb.Bottom), Math.Max(o.Right, pb.Right), Math.Max(o.Top, pb.Top))
                    : pb;
            }
        }

        if (_images.TryGetValue(mcid, out List<PageImage>? images))
        {
            foreach (PageImage im in images)
            {
                AddImage(im);
            }
        }

        if (!_words.TryGetValue(mcid, out List<(PdfHtmlTextWord Word, PdfHtmlTextLine Line)>? words))
        {
            return;
        }

        // Remember where the top-level element's text first stands in the page's reading order, so text the tree leaves out can be put among it.
        if (_lineBlock.TryGetValue(words[0].Line, out int blockIndex))
        {
            foreach (Frame anc in _frames)
            {
                if (anc.Sn is { } top && (top.Order < 0 || blockIndex < top.Order))
                {
                    top.Order = blockIndex;
                }
            }
        }

        foreach (Frame fr in _frames)
        {
            if (fr.DropText)
            {
                return;
            }
        }

        SNode target = TextTarget(out Frame style);
        string? blockLang = ParentBlock()?.Lang ?? SafeLang(_p.Context.Document.Document.Language);
        string? runLang = string.Equals(style.Lang, blockLang, StringComparison.OrdinalIgnoreCase) ? null : style.Lang;
        if (target.Runs is null)
        {
            target.Runs = [];
            _builders[target] = new RunBuilder(target.Runs);
        }

        RunBuilder rb = _builders[target];
        ActualTextOwner(out Frame? actual);
        if (actual is not null)
        {
            if (!actual.ActualDone)
            {
                actual.ActualDone = true;
                rb.AddText(actual.Node.ActualText!.Trim(), LineId(words[0].Line), false, new RunStyle(style.Bold, style.Italic, style.Code ? RunKind.Code : RunKind.Normal, null, runLang, null));
            }

            return;
        }

        bool heading = target.IsHeading;
        foreach ((PdfHtmlTextWord w, PdfHtmlTextLine line) in words)
        {
            RunStyle s = _p.StyleOf(w, line, LineProfile.Of(line).Size, runLang);
            if (style.Bold)
            {
                s = s with { Bold = true };
            }

            if (style.Italic)
            {
                s = s with { Italic = true };
            }

            if (style.Code && s.Kind == RunKind.Normal)
            {
                s = s with { Kind = RunKind.Code };
            }

            if (heading)
            {
                s = s with { Bold = false };
            }

            bool noSpace = false;
            bool sameLine = _lastWord.TryGetValue(target, out (PdfRectangle Bounds, PdfHtmlTextLine Line) last) && ReferenceEquals(last.Line, line);
            if (!sameLine)
            {
                // The text direction of a block is the direction most of its lines have.
                (int rtl, int ltr) = _dirVotes.GetValueOrDefault(target);
                if (line.Direction == PdfTextDirection.RightToLeft)
                {
                    rtl++;
                }
                else
                {
                    ltr++;
                }

                _dirVotes[target] = (rtl, ltr);
                if (rtl > ltr)
                {
                    target.Set("dir", "rtl");
                }
            }

            if (sameLine)
            {
                double gap = line.Direction == PdfTextDirection.RightToLeft ? last.Bounds.Left - w.Bounds.Right : w.Bounds.Left - last.Bounds.Right;
                noSpace = gap < w.FontSize * 0.08;
            }

            string text = RunBuilder.StripSoftHyphens(w.Text);
            if (text.Length > 0)
            {
                rb.AddText(text, LineId(line), w.NoSpaceBefore || noSpace, s);
            }

            _lastWord[target] = (w.Bounds, line);
        }
    }

    private readonly Dictionary<SNode, (int Rtl, int Ltr)> _dirVotes = new(ReferenceEqualityComparer.Instance);

    private int LineId(PdfHtmlTextLine line)
    {
        if (!_lineIds.TryGetValue(line, out int id))
        {
            _lineIds[line] = id = _p.NextLine();
        }

        return id;
    }

    private void ActualTextOwner(out Frame? owner)
    {
        owner = null;
        for (int i = _frames.Count - 1; i >= 0; i--)
        {
            if (!string.IsNullOrWhiteSpace(_frames[i].Node.ActualText))
            {
                owner = _frames[i];
                return;
            }
        }
    }

    private void CollectLabel(int mcid)
    {
        Frame? list = null;
        for (int i = _frames.Count - 1; i >= 0; i--)
        {
            if (_frames[i].Std == "L")
            {
                list = _frames[i];
                break;
            }
        }

        if (list is null || list.Label is not null || !_words.TryGetValue(mcid, out List<(PdfHtmlTextWord Word, PdfHtmlTextLine Line)>? words))
        {
            return;
        }

        list.Label = string.Join(' ', words.Select(static w => w.Word.Text));
    }

    /// <summary>The node the text of the content goes into: the nearest text element, else an implicit paragraph (or bare text) in the nearest container.</summary>
    private SNode TextTarget(out Frame style)
    {
        style = _frames[^1];
        Frame? block = ParentBlock();
        if (block is null)
        {
            return Implicit(_root, null, "p");
        }

        if (block.IsText)
        {
            return block.Sn!;
        }

        string tag = block.Std is "LI" or "TD" or "TH" or "LBody" or "Caption" or "Note" ? string.Empty : "p";
        if (block.Std == "LBody" || block.Sn!.Tag.Length == 0 && block.Std is "Document" or "NonStruct")
        {
            tag = block.Std == "LBody" ? string.Empty : "p";
        }

        return Implicit(block.Sn!, block.Node, tag);
    }

    private static SNode Implicit(SNode container, TagNode? owner, string tag)
    {
        if (container.Kids.Count > 0 && container.Kids[^1] is { Key: ImplicitKey } last && (owner is null || ((ImplicitKey)last.Key!).Node == owner))
        {
            return last;
        }

        var n = new SNode(tag);
        if (owner is not null)
        {
            n.Key = new ImplicitKey(owner);
        }

        container.Kids.Add(n);
        return n;
    }

    private void AddImage(PageImage im)
    {
        if (!_usedImages.Add(im))
        {
            return;
        }

        double w = im.Bounds.Right - im.Bounds.Left;
        double h = im.Bounds.Top - im.Bounds.Bottom;
        if (w < 4 || h < 4)
        {
            return;
        }

        Frame? fig = null;
        for (int i = _frames.Count - 1; i >= 0; i--)
        {
            if (_frames[i].Std == "Figure")
            {
                fig = _frames[i];
                break;
            }
        }

        if (fig is not null)
        {
            PdfRectangle b = im.Bounds;
            fig.Vector = fig.Vector is { } o
                ? new PdfRectangle(Math.Min(o.Left, b.Left), Math.Min(o.Bottom, b.Bottom), Math.Max(o.Right, b.Right), Math.Max(o.Top, b.Top))
                : b;
        }

        string? alt = fig is not null && !string.IsNullOrWhiteSpace(fig.Node.Alt) ? fig.Node.Alt : null;
        if (fig is null && h < _p.Stats.BodySize * 2.2 && w < _p.Stats.BodySize * 8 && _frames.Count > 0 && ParentBlock() is { } textBlock && (textBlock.IsText || textBlock.Std is "Sect" or "Section" or "Art" or "Part" or "Div" or "Document" or "NonStruct"))
        {
            // A small picture inside running text (a symbol, a piece of a formula) is part of the line, not a figure of its own.
            SNode? small = SemanticImages.Image(_p.Context, im, null);
            if (small is not null)
            {
                SNode host = textBlock.IsText ? textBlock.Sn! : Implicit(textBlock.Sn!, textBlock.Node, "p");
                if (host.Runs is null)
                {
                    host.Runs = [];
                    _builders[host] = new RunBuilder(host.Runs);
                }

                _deferred.Add((host, small));
            }

            return;
        }

        if (fig is null)
        {
            // A picture outside any figure: the tree calls it something else (a span, a paragraph). It is kept, with the text of its element as alternative text if any.
            SNode? loose = SemanticImages.Figure(_p.Context, im, null);
            if (loose is not null)
            {
                (ParentBlock()?.Sn ?? _root).Kids.Add(loose);
            }

            return;
        }

        SNode? img = SemanticImages.Image(_p.Context, im, alt);
        if (img is not null)
        {
            fig.Sn!.Kids.Add(img);
        }
    }

    // ------------------------------------------------------------------ finishing

    /// <summary>Drops what turned out empty and settles the styles of finished text. The walk is recursive but the model is at most <see cref="MaxDepth"/> deep.</summary>
    private static void Finish(SNode node, int depth)
    {
        for (int i = node.Kids.Count - 1; i >= 0; i--)
        {
            SNode k = node.Kids[i];
            if (depth < MaxDepth + 8)
            {
                Finish(k, depth + 1);
            }

            if (IsEmpty(k))
            {
                node.Kids.RemoveAt(i);
            }
        }

        if (node.Runs is { Count: > 0 } runs)
        {
            bool allBold = runs.All(static r => r.Bold);
            bool allItalic = runs.All(static r => r.Italic);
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

            if (allBold || allItalic)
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

            node.OpenEnd = true;
        }
    }

    private static bool IsEmpty(SNode n)
    {
        if (n.Runs is { Count: > 0 } || n.Kids.Count > 0)
        {
            return false;
        }

        // A table cell or row, a picture, and a figure with a description are content even with nothing in them.
        return n.Tag switch
        {
            "td" or "th" or "tr" or "img" or "input" or "a" or "hr" or "br" => false,
            "figure" => n.Get("aria-label") is null && n.Get("role") is null && n.Get("class") is null,
            _ => true,
        };
    }

    private void AddObjects(SPage page)
    {
        EmitContext c = _p.Context;
        PdfHtmlOptions o = c.Options;
        if (o.FormFields != PdfHtmlFormFields.None)
        {
            foreach (PageField f in _objects.Fields)
            {
                page.Blocks.Add(FieldNodeFor(f, o.FormFields == PdfHtmlFormFields.Controls));
            }
        }

        if (o.Annotations)
        {
            foreach (PageNote n in _objects.Notes)
            {
                var aside = new SNode("aside");
                aside.Set("class", "annotation");
                var p = new SNode("p") { Runs = [] };
                if (!string.IsNullOrWhiteSpace(n.Author))
                {
                    p.Runs.Add(new SRun { Text = n.Author.Trim() + ":", Bold = true });
                }

                p.Runs.Add(new SRun { Text = n.Text.Trim(), SpaceBefore = p.Runs.Count > 0 });
                aside.Kids.Add(p);
                page.Blocks.Add(aside);
            }
        }
    }

    private static SNode FieldNodeFor(PageField f, bool controls) => UntaggedBuilder.FieldNode(f, controls)!;
}
