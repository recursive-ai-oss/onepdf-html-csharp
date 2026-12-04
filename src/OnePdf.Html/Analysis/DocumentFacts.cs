using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>The size and weight of one line of text, summed over its words by characters.</summary>
internal readonly record struct LineProfile(double Size, bool Bold, bool Italic, int Chars, string? Font)
{
    internal static LineProfile Of(PdfHtmlTextLine line)
    {
        // The size most characters have; ties go to the smaller size so a lone large initial does not make a line a heading.
        Span<(double Size, int Chars)> sizes = stackalloc (double, int)[8];
        int n = 0;
        int chars = 0;
        int bold = 0;
        int italic = 0;
        string? font = null;
        int fontChars = 0;
        foreach (PdfHtmlTextWord w in line.Words)
        {
            int len = w.Text.Length;
            if (len == 0)
            {
                continue;
            }

            chars += len;
            if (w.IsBold)
            {
                bold += len;
            }

            if (w.IsItalic)
            {
                italic += len;
            }

            if (len > fontChars)
            {
                fontChars = len;
                font = w.FontName;
            }

            double size = Math.Round(w.FontSize * 2) / 2;
            int k = 0;
            while (k < n && sizes[k].Size != size)
            {
                k++;
            }

            if (k < n)
            {
                sizes[k].Chars += len;
            }
            else if (n < sizes.Length)
            {
                sizes[n++] = (size, len);
            }
        }

        if (chars == 0)
        {
            return new LineProfile(0, false, false, 0, null);
        }

        double best = sizes[0].Size;
        int bestChars = sizes[0].Chars;
        for (int i = 1; i < n; i++)
        {
            if (sizes[i].Chars > bestChars || sizes[i].Chars == bestChars && sizes[i].Size < best)
            {
                best = sizes[i].Size;
                bestChars = sizes[i].Chars;
            }
        }

        return new LineProfile(best, bold * 10 >= chars * 7, italic * 10 >= chars * 7, chars, font);
    }
}

/// <summary>
/// What the whole document says about its type, found by reading a bounded sample of pages: the size of body text, which larger sizes are headings and
/// in what order, how much of the text is small print, and the main font family. The same sample on the same file always gives the same answer.
/// </summary>
internal sealed class TextStats
{
    private const int MaxSamplePages = 40;

    /// <summary>Up to this many sampled pages, a heading size set on one line still counts as a level of its own.</summary>
    private const int MaxLoneSizePages = 3;

    private readonly double[] _tiers;

    private TextStats(double body, double[] tiers, double smallShare, string family, bool measured, IReadOnlySet<string>? furniture = null, TextVocabulary? vocabulary = null, IReadOnlySet<char>? letterLabels = null, double measure = 0)
    {
        BodyMeasure = measure;
        LetterLabels = letterLabels ?? EmptyLetters;
        Vocabulary = vocabulary ?? EmptyVocabulary;
        Furniture = furniture ?? EmptyFurniture;
        BodySize = body;
        _tiers = tiers;
        SmallShare = smallShare;
        Family = family;
        Measured = measured;
    }

    private static readonly HashSet<string> EmptyFurniture = [];

    private static readonly TextVocabulary EmptyVocabulary = new();

    private static readonly HashSet<char> EmptyLetters = [];

    /// <summary>
    /// The letters of lowercase single-letter labels ("a.", "b.") that open a short block of their own anywhere in the sampled pages. Section labels lettered
    /// across pages are one list although no page holds two of them next to each other.
    /// </summary>
    internal IReadOnlySet<char> LetterLabels { get; }

    /// <summary>The words the sampled pages spell out, for telling a hyphen that breaks a word from one that belongs to it.</summary>
    internal TextVocabulary Vocabulary { get; }

    /// <summary>
    /// Keys of the running heads, running feet and page numbers: text in the top or bottom band of a page that repeats, with its digits masked,
    /// on at least two sampled pages and at least 40 % of them. See <see cref="FurnitureKey"/>.
    /// </summary>
    internal IReadOnlySet<string> Furniture { get; }

    /// <summary>The size of the text most of the document is set in, in points.</summary>
    internal double BodySize { get; }

    /// <summary>
    /// The width a line of running text reaches, in points: the 90th percentile of the widths of body-size lines in blocks of at least four lines (0 when
    /// the sample held none). Text set in a column narrower than this is not wrapped to the page.
    /// </summary>
    internal double BodyMeasure { get; }

    /// <summary>The share of characters set clearly smaller than the body text (0 to 1).</summary>
    internal double SmallShare { get; }

    /// <summary>The generic family ("serif", "sans" or "mono") most characters are set in.</summary>
    internal string Family { get; }

    /// <summary>False when the sample held no text (a scanned file), so the values are guesses.</summary>
    internal bool Measured { get; }

    /// <summary>The heading sizes, largest first.</summary>
    internal IReadOnlyList<double> Tiers => _tiers;

    internal static TextStats Unmeasured { get; } = new(10, [], 0, "sans", false);

    /// <summary>The heading level a size gets: the largest heading size is 1, the next 2, and so on up to 6.</summary>
    internal int LevelOf(double size, bool bold)
    {
        if (size >= BodySize * 1.12)
        {
            int rank = 1;
            foreach (double t in _tiers)
            {
                if (t > size + 0.6)
                {
                    rank++;
                }
            }

            return Math.Min(rank, 6);
        }

        _ = bold;
        return Math.Min(_tiers.Length + 1, 6);
    }

    /// <summary>How many heading sizes are larger than <paramref name="size"/> (by more than the rounding allowance of <see cref="LevelOf"/>).</summary>
    internal int TiersAbove(double size)
    {
        int n = 0;
        foreach (double t in _tiers)
        {
            if (t > size + 0.6)
            {
                n++;
            }
        }

        return n;
    }

    internal static TextStats Measure(DocumentContext ctx, CancellationToken cancellationToken)
    {
        int count = ctx.Document.Pages.Count;
        int step = Math.Max(1, (count + MaxSamplePages - 1) / MaxSamplePages);
        var pages = new List<PdfHtmlPageText>();
        var boxes = new List<PdfRectangle>();
        var turned = new List<bool>();
        for (int i = 0; i < count; i += step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PdfPageText layer;
            try
            {
                layer = ctx.Extractor.ExtractPage(i, cancellationToken);
            }
            catch (PdfException)
            {
                continue;
            }

            if (PdfHtmlTextSources.IsTextLayerUsable(layer))
            {
pages.Add(PdfHtmlPageText.FromTextLayer(layer));
                // The text layer is in the displayed page's space: a page turned by /Rotate has its width and height swapped, so its running heads and
                // feet only fall in the top and bottom bands when measured against the displayed box, not the unrotated crop box.
                int rot = ((ctx.Document.Pages[i].Rotate % 360) + 360) % 360;
                turned.Add(rot is 90 or 270);
                boxes.Add(layer.Width > 0 && layer.Height > 0 ? new PdfRectangle(0, 0, layer.Width, layer.Height) : ctx.Document.Pages[i].CropBox);
            }
        }

        TextStats stats = From(pages);
        return stats.Measured ? new TextStats(stats.BodySize, [.. stats._tiers], stats.SmallShare, stats.Family, true, FindFurniture(pages, boxes, turned), stats.Vocabulary, stats.LetterLabels, stats.BodyMeasure) : stats;
    }

    private const double BandShare = 0.12;

    /// <summary>
    /// What marks a block as running head, foot or page number: which band of the page it sits in and its text with every run of digits masked,
    /// so "Page 3" and "Page 4" are one thing. Null when the block is not in a band, is empty or is long.
    /// </summary>
    internal static string? FurnitureKey(PdfHtmlTextBlock block, PdfRectangle page, bool turned = false)
    {
        if (block.Lines.Count is 0 or > 3)
        {
            return null;
        }

        // A page turned a quarter for display keeps the margins of the page as it was made: its band is as deep as the unturned page's, which is the displayed width.
        double band = (turned ? page.Width : page.Height) * BandShare;
        string where = block.Bounds.Bottom >= page.Top - band ? "T" : block.Bounds.Top <= page.Bottom + band ? "B" : "";
        if (where.Length == 0)
        {
            return null;
        }

        var sb = new System.Text.StringBuilder(where, 64);
        sb.Append('|');
        bool digits = false;
        foreach (PdfHtmlTextLine l in block.Lines)
        {
            foreach (PdfHtmlTextWord w in l.Words)
            {
                foreach (char c in w.Text)
                {
                    if (char.IsAsciiDigit(c))
                    {
                        if (!digits)
                        {
                            sb.Append('#');
                        }

                        digits = true;
                    }
                    else
                    {
                        digits = false;
                        sb.Append(char.ToLowerInvariant(c));
                    }
                }

                digits = false;
                sb.Append(' ');
                if (sb.Length > 200)
                {
                    return null;
                }
            }
        }

        return sb.Length > 3 ? sb.ToString() : null;
    }

    /// <summary>
    /// The first and the last line of a block of more than three lines, each as a block of its own, when it does not overlap the line next to it: the text layer
    /// may have kept a running head or foot in one block with the page's text. Only lines in a band of the page that repeat on other pages become furniture
    /// (see <see cref="FurnitureKey"/>), so a first line that is just a first line is untouched.
    /// </summary>
    internal static IEnumerable<(PdfHtmlTextBlock Mini, bool Head)> EdgeLines(PdfHtmlTextBlock b)
    {
        int n = b.Lines.Count;
        if (b.IsTable || b.Role != PdfTextRole.Body || n <= 3)
        {
            yield break;
        }

        foreach (bool head in new[] { true, false })
        {
            PdfHtmlTextLine l = head ? b.Lines[0] : b.Lines[n - 1];
            PdfHtmlTextLine near = head ? b.Lines[1] : b.Lines[n - 2];
            double gap = head ? l.Bounds.Bottom - near.Bounds.Top : near.Bounds.Bottom - l.Bounds.Top;
            if (!l.IsVertical && l.Words.Count > 0 && gap >= -1)
            {
                yield return (new PdfHtmlTextBlock([l], l.Bounds, PdfTextRole.Body, false), head);
            }
        }
    }

    private static HashSet<string> FindFurniture(List<PdfHtmlPageText> pages, List<PdfRectangle> boxes, List<bool> turned)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (pages.Count < 2)
        {
            return result;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < pages.Count; i++)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PdfHtmlTextBlock b in pages[i].Blocks)
            {
                if (FurnitureKey(b, boxes[i], turned[i]) is { } key && seen.Add(key))
                {
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }

                foreach ((PdfHtmlTextBlock mini, _) in EdgeLines(b))
                {
                    if (FurnitureKey(mini, boxes[i], turned[i]) is { } edgeKey && seen.Add(edgeKey))
                    {
                        counts[edgeKey] = counts.GetValueOrDefault(edgeKey) + 1;
                    }
                }
            }
        }

        int need = Math.Max(2, (int)Math.Ceiling(pages.Count * 0.4));
        foreach (KeyValuePair<string, int> kv in counts)
        {
            if (kv.Value >= need)
            {
                result.Add(kv.Key);
            }
        }

        return result;
    }

    /// <summary>The statistics of one page alone, for a document whose sample held no text of its own (a scan whose text is recognised page by page).</summary>
    internal static TextStats OfPage(PdfHtmlPageText page) => From([page]);

    private static TextStats From(List<PdfHtmlPageText> pages)
    {
        var sizeChars = new Dictionary<double, long>();
        var tierLines = new Dictionary<double, int>();
        var lineSizes = new List<(double Size, int Chars)>();
        var lineWidths = new List<(double Size, double Width)>();
        var familyChars = new Dictionary<string, long>(StringComparer.Ordinal);
        long total = 0;
        var vocabulary = new TextVocabulary();
        var letters = new HashSet<char>();
        foreach (PdfHtmlPageText page in pages)
        {
            foreach (PdfHtmlTextBlock b in page.Blocks)
            {
                if (b.Lines.Count <= 2 && b.Lines[0].Words.Count >= 2 && b.Lines[0].Words[0].Text is { Length: 2 } lw && lw[1] == '.' && char.IsAsciiLetterLower(lw[0]))
                {
                    letters.Add(lw[0]);
                }

                foreach (PdfHtmlTextLine vl in b.Lines)
                {
                    foreach (PdfHtmlTextWord vw in vl.Words)
                    {
                        vocabulary.Add(vw.Text);
                    }
                }

                if (b.Role != PdfTextRole.Body)
                {
                    continue;
                }

                foreach (PdfHtmlTextLine l in b.Lines)
                {
                    foreach (PdfHtmlTextWord w in l.Words)
                    {
                        if (w.Text.Length == 0)
                        {
                            continue;
                        }

                        double s = Math.Round(w.FontSize * 2) / 2;
                        sizeChars[s] = sizeChars.GetValueOrDefault(s) + w.Text.Length;
                        string fam = FontStyle.Family(w.FontName);
                        familyChars[fam] = familyChars.GetValueOrDefault(fam) + w.Text.Length;
                        total += w.Text.Length;
                    }

                    LineProfile p = LineProfile.Of(l);
                    if (p.Chars > 0)
                    {
                        lineSizes.Add((p.Size, p.Chars));
                        if (b.Lines.Count >= 4 && !l.IsVertical && l.Direction == PdfTextDirection.LeftToRight)
                        {
                            lineWidths.Add((p.Size, l.Bounds.Right - l.Bounds.Left));
                        }
                    }
                }
            }
        }

        if (total == 0)
        {
            return Unmeasured;
        }

        double body = 0;
        long bodyChars = -1;
        foreach (KeyValuePair<double, long> kv in sizeChars.OrderBy(static k => k.Key))
        {
            if (kv.Value > bodyChars)
            {
                body = kv.Key;
                bodyChars = kv.Value;
            }
        }

        long small = 0;
        foreach (KeyValuePair<double, long> kv in sizeChars)
        {
            if (kv.Key <= body * 0.93 && kv.Key >= body * 0.6)
            {
                small += kv.Value;
            }
        }

        foreach ((double size, int chars) in lineSizes)
        {
            if (size >= body * 1.12 && chars <= 200)
            {
                tierLines[size] = tierLines.GetValueOrDefault(size) + 1;
            }
        }

        // A tier is a run of sizes within a tenth of its largest size, so a ladder of close sizes (14, 13, 12 pt) is cut where the page cuts it instead of
        // chaining into one level; it is known by its smallest size, so every size in it ranks the same. In a document of more than a few pages a size set
        // on a single line is a pull quote or a sidebar title, not a level of the outline, unless it is the largest size (a title that stands alone).
        var tiers = new List<double>();
        double top = 0;
        foreach (double s in tierLines.Keys.OrderByDescending(static k => k))
        {
            if (tierLines[s] < 2 && pages.Count > MaxLoneSizePages && tiers.Count > 0)
            {
                continue;
            }

            if (tiers.Count == 0 || top / s > 1.1)
            {
                tiers.Add(s);
                top = s;
            }
            else
            {
                tiers[^1] = s;
            }
        }

        double[] widths = [.. lineWidths.Where(w => Math.Abs(w.Size - body) <= body * 0.1).Select(static w => w.Width).Order()];
        double measure = widths.Length >= 8 ? widths[(int)(0.9 * (widths.Length - 1))] : 0;
        string family = familyChars.OrderByDescending(static k => k.Value).ThenBy(static k => k.Key, StringComparer.Ordinal).First().Key;
        return new TextStats(body, [.. tiers.Take(6)], (double)small / total, family, true, null, vocabulary, letters, measure);
    }
}

/// <summary>The document-wide facts the reflowing output needs, each worked out once on first use and shared by every page.</summary>
internal sealed class DocumentFacts
{
    private readonly DocumentContext _context;
    private readonly Lazy<TextStats> _stats;
    private readonly Lazy<TagIndex?> _tags;
    private readonly Lazy<Dictionary<PdfDictionary, PdfFormField>> _widgets;
    private readonly Lazy<HashSet<int>> _repeatedImages;

    internal DocumentFacts(DocumentContext context)
    {
        _context = context;
        _stats = new Lazy<TextStats>(() => TextStats.Measure(_context, CancellationToken.None), LazyThreadSafetyMode.ExecutionAndPublication);
        _tags = new Lazy<TagIndex?>(() => TagIndex.Build(_context.Document, CancellationToken.None), LazyThreadSafetyMode.ExecutionAndPublication);
        _widgets = new Lazy<Dictionary<PdfDictionary, PdfFormField>>(BuildWidgets, LazyThreadSafetyMode.ExecutionAndPublication);
        _repeatedImages = new Lazy<HashSet<int>>(FindRepeatedImages, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// True when the picture object is one the document draws on most of its pages (a logo, a banner, a badge in the page header): page furniture, not content.
    /// Decided from the pages' resource dictionaries and a scan of their content for the draw operator, so it costs no interpretation.
    /// </summary>
    internal bool IsRepeatedImage(int objectNumber) => objectNumber > 0 && _repeatedImages.Value.Contains(objectNumber);

    private const int MaxImageSamplePages = 400;

    private HashSet<int> FindRepeatedImages()
    {
        var result = new HashSet<int>();
        PdfDocument doc = _context.Document;
        int pages = Math.Min(doc.Pages.Count, MaxImageSamplePages);
        if (pages < 3)
        {
            return result;
        }

        // Pass 1 from the resource dictionaries (cheap); pass 2 confirms the candidates against the content, because a Resources dictionary shared by every
        // page lists every picture of the document whether or not the page draws it.
        var listed = new Dictionary<int, int>();
        for (int i = 0; i < pages; i++)
        {
            foreach ((int number, _) in ImagesListed(doc.Pages[i]))
            {
                listed[number] = listed.GetValueOrDefault(number) + 1;
            }
        }

        int need = Math.Max(3, (int)Math.Ceiling(pages * 0.6));
        if (!listed.Any(kv => kv.Value >= need))
        {
            return result;
        }

        var drawn = new Dictionary<int, int>();
        for (int i = 0; i < pages; i++)
        {
            PdfPage page = doc.Pages[i];
            var candidates = ImagesListed(page).Where(c => listed[c.Number] >= need).ToList();
            if (candidates.Count == 0)
            {
                continue;
            }

            foreach ((int number, string key) in candidates)
            {
                if (PageDraws(page, key))
                {
                    drawn[number] = drawn.GetValueOrDefault(number) + 1;
                }
            }
        }

        foreach (KeyValuePair<int, int> kv in drawn)
        {
            if (kv.Value >= need)
            {
                result.Add(kv.Key);
            }
        }

        return result;
    }

    private static List<(int Number, string Key)> ImagesListed(PdfPage page)
    {
        var found = new List<(int, string)>();
        try
        {
            PdfDictionary? xo = page.Resources?.GetDictionary("XObject");
            if (xo is null)
            {
                return found;
            }

            foreach (string key in xo.Keys)
            {
                if (xo.GetRaw(key) is PdfReference r && xo.Get(key) is PdfStream s && s.Dictionary.GetName("Subtype") == "Image")
                {
                    found.Add((r.Number, key));
                }
            }
        }
        catch (PdfException)
        {
        }

        return found;
    }

    private const int MaxContentScanBytes = 8 * 1024 * 1024;

    /// <summary>True when the page's own content has "/key Do" (a picture drawn from inside a form is not seen, which only makes the rule more cautious).</summary>
    private static bool PageDraws(PdfPage page, string key)
    {
        byte[] name = System.Text.Encoding.Latin1.GetBytes("/" + key);
        try
        {
            foreach (PdfStream cs in page.ContentStreams)
            {
                ReadOnlyMemory<byte> data = cs.GetDecodedBytes(CancellationToken.None);
                if (data.Length > MaxContentScanBytes)
                {
                    continue;
                }

                ReadOnlySpan<byte> all = data.Span;
                int from = 0;
                while (from < all.Length)
                {
                    int at = all[from..].IndexOf(name);
                    if (at < 0)
                    {
                        break;
                    }

                    int p = from + at + name.Length;
                    from = p;
                    if (p < all.Length && !IsSpace(all[p]))
                    {
                        continue;
                    }

                    while (p < all.Length && IsSpace(all[p]))
                    {
                        p++;
                    }

                    if (p + 1 < all.Length && all[p] == (byte)'D' && all[p + 1] == (byte)'o' && (p + 2 == all.Length || IsSpace(all[p + 2])))
                    {
                        return true;
                    }
                }
            }
        }
        catch (PdfException)
        {
        }

        return false;
    }

    private static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or (byte)'\f' or 0;

    /// <summary>The type facts of the document, from a bounded sample of its pages.</summary>
    internal TextStats Stats => _stats.Value;

    /// <summary>The structure tree cut up by page, or null when the file is untagged or its tree holds no page content.</summary>
    internal TagIndex? Tags => _tags.Value;

    /// <summary>The form field a widget annotation belongs to, or null.</summary>
    internal PdfFormField? FieldOf(PdfDictionary widget) => _widgets.Value.TryGetValue(widget, out PdfFormField? f) ? f : null;

    private Dictionary<PdfDictionary, PdfFormField> BuildWidgets()
    {
        var map = new Dictionary<PdfDictionary, PdfFormField>(ReferenceEqualityComparer.Instance);
        PdfAcroForm? form = _context.Document.Form;
        if (form is null)
        {
            return map;
        }

        int seen = 0;
        foreach (PdfFormField f in form.TerminalFields)
        {
            if (++seen > 100_000)
            {
                break;
            }

            foreach (PdfDictionary w in f.Widgets)
            {
                map[w] = f;
            }
        }

        return map;
    }
}
