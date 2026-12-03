using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>An outline entry that points at a page.</summary>
internal readonly record struct OutlineEntry(int Level, string Key);

/// <summary>What every page of one conversion shares: the document, the options, the extractor and the document-level lookups built from the outline.</summary>
internal sealed class DocumentContext
{
    private const int MaxOutlineItems = 100_000;

    /// <summary>Twelve megapixels: one photograph of a typical scan at a time, or several small pictures.</summary>
    private const long ImageBudgetPixels = 12_000_000;
    private readonly Lazy<Dictionary<int, List<OutlineEntry>>> _outline;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string?> _rasterVerdicts = new();

    internal DocumentContext(PdfDocument document, PdfHtmlOptions options, InputData input)
    {
        // Set before any font is loaded: the provider remembers which substitute font each name got, for the licence notice of its web font.
        Notices = new FontNotices(document.FontProvider);
        document.FontProvider = Notices;
        Document = document;
        Options = options;
        Input = input;
        TextSource = options.TextSource ?? PdfHtmlTextSources.TextLayer;
        Extractor = PdfTextExtractor.Create(document, new PdfTextOptions
        {
            RetainGlyphs = true,
            MaxDegreeOfParallelism = 1,
            // Text from an untrusted file goes into HTML: directional overrides in it could make the page read differently from its text.
            RemoveBidiControls = true,
        });
        _outline = new Lazy<Dictionary<int, List<OutlineEntry>>>(BuildOutline, LazyThreadSafetyMode.ExecutionAndPublication);
        Facts = new DocumentFacts(this);
    }

    internal PdfDocument Document { get; }

    /// <summary>Bounds the pictures decoded and converted at once across the pages converting in parallel.</summary>
    internal ImageBudget Images { get; } = new(ImageBudgetPixels);

    /// <summary>
    /// A random text, new for every conversion, that marks where an inline picture goes in a page's HTML. Nothing from the PDF can contain it, and it
    /// never reaches the output: the sink replaces each placeholder with the picture.
    /// </summary>
    internal string AssetNonce { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));

    /// <summary>The document's font provider, which knows the open-licence fonts the substitutes come from.</summary>
    internal FontNotices Notices { get; }

    internal PdfHtmlOptions Options { get; }

    internal InputData Input { get; }

    internal IPdfHtmlTextSource TextSource { get; }

    internal PdfTextExtractor Extractor { get; }

    /// <summary>Document-wide facts for the reflowing output (type statistics, structure tree by page, form fields).</summary>
    internal DocumentFacts Facts { get; }

    /// <summary>The zero-based indices being converted, ascending.</summary>
    internal IReadOnlyList<int> SelectedPages { get; set; } = [];

    internal HashSet<int> SelectedSet { get; set; } = [];

    /// <summary>Outline entries by the zero-based page they point to, in outline order.</summary>
    internal IReadOnlyDictionary<int, List<OutlineEntry>> Outline => _outline.Value;

    /// <summary>
    /// Draws a page picture; the bridge parses the file itself, so this needs the file's bytes. Every page picture of the conversion comes through here.
    /// </summary>
    /// <exception cref="OneImage.ImageLimitException">The page's strokes are too costly to draw (see <see cref="RasterBudget"/>), or the bridge cannot draw it.</exception>
    internal OneImage.Image RenderPage(int pageIndex, double dpi, CancellationToken cancellationToken)
    {
        // Counted once per page and remembered: the same page is asked for by the text source, the analysis and the emitter.
        string? tooCostly = _rasterVerdicts.GetOrAdd(pageIndex, i => RasterBudget.Check(Document.Pages[i], cancellationToken));
        if (tooCostly is not null)
        {
            throw new OneImage.ImageLimitException(tooCostly);
        }

        return PageRasterizer.Render(Input.GetBytes(), pageIndex, dpi, Options, cancellationToken);
    }

    internal static string NormalizeKey(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        bool space = true;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!space)
                {
                    sb.Append(' ');
                    space = true;
                }

                continue;
            }

            sb.Append(char.ToLowerInvariant(c));
            space = false;
        }

        return sb.ToString().TrimEnd();
    }

    private Dictionary<int, List<OutlineEntry>> BuildOutline()
    {
        var map = new Dictionary<int, List<OutlineEntry>>();
        // An explicit stack: outline depth comes from the file.
        var stack = new Stack<(PdfOutlineItem Item, int Level)>();
        for (int i = Document.Outline.Count - 1; i >= 0; i--)
        {
            stack.Push((Document.Outline[i], 1));
        }

        int seen = 0;
        while (stack.Count > 0 && seen++ < MaxOutlineItems)
        {
            (PdfOutlineItem item, int level) = stack.Pop();
            PdfDestination? d = item.Destination ?? item.Action?.Destination;
            string key = NormalizeKey(item.Title);
            if (d is { PageIndex: >= 0 } && key.Length > 0)
            {
                if (!map.TryGetValue(d.PageIndex, out List<OutlineEntry>? list))
                {
                    map[d.PageIndex] = list = [];
                }

                list.Add(new OutlineEntry(level, key));
            }

            for (int i = item.Children.Count - 1; i >= 0; i--)
            {
                stack.Push((item.Children[i], level + 1));
            }
        }

        return map;
    }
}
