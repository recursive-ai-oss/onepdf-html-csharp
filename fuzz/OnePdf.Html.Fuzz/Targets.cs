using System.Globalization;
using OnePdf.Html.Ocr;
using OnePdf.Html.Render;
using OnePdf.Html.Safety;
using OnePdf.Text;

namespace OnePdf.Html.Fuzz;

/// <summary>An invariant the converters promise did not hold. Reported by libFuzzer as a crash.</summary>
internal sealed class InvariantException(string message) : Exception(message);

/// <summary>What may leave a public method: the typed errors, argument mistakes and cancellation. Anything else is a finding.</summary>
internal static class Typed
{
    public static bool Is(Exception e) =>
        e is PdfException or PdfHtmlLimitException or HtmlToPdfException or ArgumentException or OperationCanceledException;
}

/// <summary>Collects a conversion into memory the way a file sink would, so the whole output can be checked.</summary>
internal sealed class MemorySink(PdfHtmlAssetMode assets, bool share) : IPdfHtmlSink
{
    public readonly List<string> Documents = [];
    public readonly List<PdfHtmlPage> Pages = [];
    private PdfHtmlDocumentShell? _shell;

    public PdfHtmlAssetMode AssetMode => assets;
    public string AssetPathPrefix => assets == PdfHtmlAssetMode.Files ? "assets/" : string.Empty;
    public bool PagesShareDocument => share;
    public string GetPageUrl(int pageIndex) => share ? "#page-" + (pageIndex + 1).ToString(CultureInfo.InvariantCulture) : "page-" + (pageIndex + 1).ToString(CultureInfo.InvariantCulture) + ".html";
    public void BeginDocument(PdfHtmlDocumentShell shell) => _shell = shell;

    public void WritePage(PdfHtmlPage page)
    {
        Pages.Add(page);
        foreach (PdfHtmlAsset asset in page.Assets)
        {
            // Asset paths must stay under the sink's prefix: a path that climbs out of it would write outside the output folder.
            if (!asset.Path.StartsWith(AssetPathPrefix, StringComparison.Ordinal) && assets == PdfHtmlAssetMode.Files
                || asset.Path.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(asset.Path))
            {
                throw new InvariantException("asset path leaves the output folder: " + asset.Path);
            }
        }

        if (!share && _shell is { } shell)
        {
            Documents.Add(shell.Prefix + page.Html + shell.Suffix);
        }
    }

    public void EndDocument(PdfHtmlIndex index)
    {
        if (share && _shell is { } shell)
        {
            Documents.Add(shell.Prefix + string.Concat(Pages.Select(static p => p.Html)) + shell.Suffix);
        }
        else
        {
            Documents.Add(index.Html);
        }
    }
}

/// <summary>PDF to HTML, whole conversion: both modes, one page or all, joined or page by page, text and file assets.</summary>
internal static class ConvertTarget
{
    private static readonly PdfLimits Limits = new()
    {
        MaxDecodedStreamBytes = 32L << 20,
        MaxImagePixels = 1L << 24,
        MaxOperatorsPerPage = 1 << 20,
        MaxObjects = 1 << 20,
    };

    public static PdfHtmlOptions Options(byte flags, PdfHtmlMode mode) => new()
    {
        Mode = mode,
        Limits = Limits,
        MaxInputBytes = 8L << 20,
        MaxOutputBytesPerPage = 32L << 20,
        MaxAssetsPerPage = 512,
        MaxDegreeOfParallelism = 1,
        RasterDpi = 72,
        MaxRasterPixels = 1 << 22,
        Fonts = (flags & 1) != 0 ? PdfHtmlFontMode.CssFamilies : PdfHtmlFontMode.WebFonts,
        HeadersAndFooters = (PdfHtmlHeaderFooter)((flags >> 1) % 3),
        PageBoundaries = (flags & 8) != 0 ? PdfHtmlPageBoundaries.Section : PdfHtmlPageBoundaries.Marker,
        FormFields = (PdfHtmlFormFields)((flags >> 4) % 3),
        Annotations = (flags & 64) != 0,
        PageRanges = (flags & 128) != 0 ? PdfHtmlPageRanges.Parse("1") : PdfHtmlPageRanges.All,
    };

    public static void Run(ReadOnlySpan<byte> data, PdfHtmlMode mode)
    {
        if (data.Length < 3)
        {
            return;
        }

        byte flags = data[0];
        byte api = data[1];
        byte[] pdf = data[2..].ToArray();
        PdfHtmlOptions options = Options(flags, mode);
        try
        {
            if ((api & 1) == 0)
            {
                string html = PdfHtml.Convert(pdf, options);
                Expect(html, "joined document");
                return;
            }

            bool files = (api & 2) != 0;
            bool share = (api & 4) == 0;
            var sink = new MemorySink(files ? PdfHtmlAssetMode.Files : PdfHtmlAssetMode.Inline, share);
            using var converter = PdfHtmlConverter.Open(pdf, options);
            if ((api & 8) != 0 && converter.PageCount > 0)
            {
                // One page on its own, as a caller who converts pages lazily does.
                PdfHtmlPage page = converter.ConvertPage(converter.SelectedPages.Count > 0 ? converter.SelectedPages[0] : 0, sink);
                PdfHtmlDocumentShell shell = converter.CreateShell();
                Expect(shell.Prefix + page.Html + shell.Suffix, "single page");
                return;
            }

            converter.ConvertTo(sink);
            foreach (string doc in sink.Documents)
            {
                Expect(doc, "page-by-page document");
            }
        }
        catch (Exception e) when (Typed.Is(e))
        {
        }
    }

    internal static void Expect(string html, string what)
    {
        List<string> problems = OutputSafety.Check(html, 5);
        if (problems.Count > 0)
        {
            throw new InvariantException("output breaks the safety rules (" + what + "): " + string.Join(" | ", problems));
        }
    }
}

/// <summary>
/// A text source that stands in for the recognizer: the fuzz input decides the blocks, lines, words, boxes, roles and tables it returns,
/// so the emitters meet any text model a recognizer could produce. Also exercises the OCR package's language-tag and option checks.
/// </summary>
internal static class OcrTarget
{
    private sealed class Stand(byte[] script) : IPdfHtmlTextSource
    {
        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            var r = new Reader(script);
            var blocks = new List<PdfHtmlTextBlock>();
            int nb = r.Next() % 6;
            for (int b = 0; b < nb && !r.Done; b++)
            {
                var lines = new List<PdfHtmlTextLine>();
                int nl = 1 + (r.Next() % 4);
                for (int l = 0; l < nl; l++)
                {
                    var words = new List<PdfHtmlTextWord>();
                    int nw = 1 + (r.Next() % 6);
                    for (int w = 0; w < nw; w++)
                    {
                        words.Add(Word(r, request));
                    }

                    PdfRectangle box = Box(r, request);
                    lines.Add(new PdfHtmlTextLine(words, box, (PdfTextDirection)(r.Next() % 2), (r.Next() & 1) != 0));
                }

                int kind = r.Next();
                blocks.Add(new PdfHtmlTextBlock(lines, Box(r, request), (PdfTextRole)(kind % 3), (kind & 8) != 0) { Kind = (PdfHtmlTextBlockKind)((kind >> 4) % 5) });
            }

            var tables = new List<PdfHtmlTextTable>();
            if ((r.Next() & 1) != 0)
            {
                int rows = 1 + (r.Next() % 4);
                int cols = 1 + (r.Next() % 4);
                var cells = new List<PdfHtmlTextTableCell>();
                int nc = r.Next() % 8;
                for (int c = 0; c < nc; c++)
                {
                    int cr = r.Next() % rows;
                    int cc = r.Next() % cols;
                    cells.Add(new PdfHtmlTextTableCell(cr, cc, 1 + (r.Next() % 2), 1 + (r.Next() % 2), Box(r, request), [Word(r, request)]));
                }

                tables.Add(new PdfHtmlTextTable(Box(r, request), rows, cols, cells, blocks.Count > 0 ? r.Next() % (blocks.Count + 1) - 1 : -1));
            }

            return new PdfHtmlPageText((PdfHtmlTextOrigin)(r.Next() % 2), blocks) { Tables = tables };
        }

        private static PdfHtmlTextWord Word(Reader r, PdfHtmlTextRequest request)
        {
            // Words are drawn from a pool that holds markup, bidi controls, quotes and lone surrogates.
            string text = Pool[r.Next() % Pool.Length];
            int flags = r.Next();
            return new PdfHtmlTextWord(text, Box(r, request), (flags % 5) * 4.0, (flags & 8) != 0)
            {
                IsBold = (flags & 16) != 0,
                IsItalic = (flags & 32) != 0,
                FontName = (flags & 64) != 0 ? "Fo\"o<b>" : null,
                MarkedContentId = (flags & 128) != 0 ? r.Next() : -1,
                NoSpaceBefore = (flags & 256) != 0,
            };
        }

        private static PdfRectangle Box(Reader r, PdfHtmlTextRequest request)
        {
            // Mostly on the page, sometimes far off it, empty or inverted; always finite.
            double w = Math.Max(1, request.Width);
            double h = Math.Max(1, request.Height);
            int mode = r.Next() % 8;
            double scale = mode == 7 ? 1e6 : mode == 6 ? 0.001 : 1.2;
            double x0 = ((r.Next() / 255.0) - 0.1) * w * scale;
            double y0 = ((r.Next() / 255.0) - 0.1) * h * scale;
            double x1 = x0 + (r.Next() / 255.0 * w * 0.5 * (mode == 5 ? -1 : 1));
            double y1 = y0 + (r.Next() / 255.0 * h * 0.2 * (mode == 4 ? 0 : 1));
            return new PdfRectangle(x0, y0, x1, y1);
        }
    }

    private sealed class Reader(byte[] data)
    {
        private int _at;
        public bool Done => _at >= data.Length;
        public int Next() => _at < data.Length ? data[_at++] : 0;
    }

    private static readonly string[] Pool =
    [
        "word", "a", "<script>alert(1)</script>", "&amp;", "\"quoted\"", "'x'", "javascript:alert(1)", "\u202Ertl\u202C", "\u05E9\u05DC\u05D5\u05DD", "\u0627\u0644\u0639\u0631\u0628\u064A\u0629",
        "\uD800", "\uDC00x", "\0", "\u0001", "\uFFFF", "-", "\u00AD", "1.", "\u2022", "http://example.org/", "]]>", "<!--", "\u3042\u3044", "", " ", "\n", "e\u0301",
    ];

    private static byte[]? s_seedPdf;

    private static byte[] SeedPdf()
    {
        if (s_seedPdf is { } cached)
        {
            return cached;
        }

        string root = Repo.Root();
        string[] candidates = ["testdata/generated/chrome-single-column-en.pdf", "testdata/generated/chrome-table-en.pdf"];
        s_seedPdf = File.ReadAllBytes(Path.Combine(root, candidates.First(c => File.Exists(Path.Combine(root, c)))));
        return s_seedPdf;
    }

    public static void Run(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return;
        }

        byte sel = data[0];
        byte[] rest = data[1..].ToArray();
        try
        {
            if ((sel & 1) == 0)
            {
                // The language-tag parser and the option checks of the real source.
                string[] tags = Encoding.UTF8.GetString(rest).Split([',', ' ', '\0'], StringSplitOptions.RemoveEmptyEntries);
                foreach (string t in tags)
                {
                    if (LanguageTags.IsWellFormed(t))
                    {
                        _ = LanguageTags.IsReadable(t);
                    }
                }

                using var src = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Never, Languages = tags.Take(8).ToArray() });
                return;
            }

            PdfHtmlMode mode = (sel & 2) != 0 ? PdfHtmlMode.FixedLayout : PdfHtmlMode.Semantic;
            PdfHtmlOptions o = ConvertTarget.Options(sel, mode);
            o = new PdfHtmlOptions
            {
                Mode = o.Mode, Limits = o.Limits, MaxInputBytes = o.MaxInputBytes, MaxOutputBytesPerPage = o.MaxOutputBytesPerPage, MaxAssetsPerPage = o.MaxAssetsPerPage,
                MaxDegreeOfParallelism = 1, RasterDpi = 72, MaxRasterPixels = o.MaxRasterPixels, Fonts = o.Fonts, HeadersAndFooters = o.HeadersAndFooters,
                PageBoundaries = o.PageBoundaries, FormFields = o.FormFields, Annotations = o.Annotations, PageRanges = PdfHtmlPageRanges.Parse("1"),
                TextSource = new Stand(rest),
            };
            ConvertTarget.Expect(PdfHtml.Convert(SeedPdf(), o), "document with a stand-in text source");
        }
        catch (Exception e) when (Typed.Is(e))
        {
        }
    }
}

/// <summary>HTML to PDF header and footer templates: the sanitiser that rewrites a template, then a whole conversion that uses it.</summary>
internal static class TemplateTarget
{
    public static void Run(ReadOnlySpan<byte> data)
    {
        string template = Encoding.UTF8.GetString(data);
        if (template.Length > HtmlHeaderFooter.MaxHtmlLength)
        {
            template = template[..HtmlHeaderFooter.MaxHtmlLength];
        }

        try
        {
            _ = TemplateMarkup.IsRich(template);
            string wrapped = TemplateMarkup.Wrap("center", template, "Title <b>", "http://example.org/?a=1&b=2", "Date \"x\"");
            // The sanitiser's contract is about markup: no script, embedding or handler survives. Where a link or an image points is decided later
            // by the link policy and the resource policy, which the HTML target covers end to end.
            List<string> problems = OutputSafety.Check("<!DOCTYPE html><html><head><title>t</title></head><body>" + wrapped + "</body></html>", 5, OutputChecks.Markup);
            if (problems.Count > 0)
            {
                throw new InvariantException("template output breaks the safety rules: " + string.Join(" | ", problems) + " from " + Short(template));
            }
        }
        catch (Exception e) when (Typed.Is(e))
        {
        }
    }

    private static string Short(string s) => s.Length <= 200 ? s : s[..200] + "...";
}

/// <summary>
/// HTML to PDF with the options this layer adds: input split on NUL into the document and its header and footer templates, flags for links,
/// tagging, outline and slots. Files are read only from an empty folder and the network is off, as in the defaults.
/// </summary>
internal static class HtmlTarget
{
    private static readonly string Sandbox = Path.Combine(Environment.GetEnvironmentVariable("ONEPDF_FUZZ_WORK") ?? Path.GetTempPath(), "html-sandbox");

    public static void Run(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return;
        }

        byte flags = data[0];
        string[] parts = Encoding.UTF8.GetString(data[1..]).Split('\0');
        string html = parts[0];
        string? header = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        string? footer = parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null;
        string? text = parts.Length > 3 && parts[3].Length > 0 ? parts[3] : null;
        Directory.CreateDirectory(Sandbox);
        var options = new HtmlToPdfOptions
        {
            PageSize = HtmlPageSize.FromPoints(300, 400),
            Margins = HtmlMargins.FromMillimeters(10),
            // An HTML template cannot be combined with slot texts, so each side uses one or the other.
            Header = (flags & 1) == 0 ? null : (flags & 64) != 0
                ? new HtmlHeaderFooter { Html = header }
                : new HtmlHeaderFooter { Center = text, Left = text, Right = "<span class=\"pageNumber\"></span>", Style = text ?? "color: red" },
            Footer = (flags & 2) == 0 ? null : (flags & 128) != 0
                ? new HtmlHeaderFooter { Html = footer }
                : new HtmlHeaderFooter { Center = text },
            Links = (HtmlLinkPolicy)((flags >> 2) % 4),
            Outline = (flags & 16) != 0 ? new HtmlOutlineOptions() : null,
            Tagged = (flags & 32) != 0,
            Compress = false,
            MaxPages = 20,
            MaxDegreeOfParallelism = 1,
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = new byte[16],
        };

        try
        {
            byte[] pdf = HtmlToPdf.ConvertHtml(html, options, Sandbox);
            if (pdf.Length < 8 || pdf[0] != '%' || pdf[1] != 'P')
            {
                throw new InvariantException("output is not a PDF");
            }

            using PdfDocument doc = PdfDocument.Open(pdf);
            _ = doc.PageCount;
            if (doc.JavaScript.Count > 0)
            {
                throw new InvariantException("the PDF carries JavaScript");
            }

            // The link policy decides which targets become links: the default keeps web and mail addresses only.
            if (options.Links != HtmlLinkPolicy.All)
            {
                foreach (PdfPage page in doc.Pages)
                {
                    foreach (PdfAnnotation annotation in page.Annotations)
                    {
                        string? uri = annotation.Uri ?? annotation.Action?.Uri;
                        if (uri is null)
                        {
                            continue;
                        }

                        string? scheme = OutputSafety.SchemeOf(uri);
                        if (options.Links != HtmlLinkPolicy.Web || scheme is not ("http" or "https" or "mailto" or "tel"))
                        {
                            throw new InvariantException("a link the policy should have dropped: " + uri);
                        }
                    }
                }
            }
        }
        catch (Exception e) when (Typed.Is(e))
        {
        }
    }
}

/// <summary>
/// The command line. The input bytes become the argument list and standard input; the working folder is an empty sandbox, so a path argument
/// can only name something inside it. Option names come from the tool's own vocabulary (picked by byte) mixed with arbitrary values, and
/// values lose their path separators so nothing outside the sandbox can be read or written; options that open the network are never passed.
/// </summary>
internal static class CliTarget
{
    private static readonly string[] Options =
    [
        "to-html", "to-pdf", "-o", "-m", "--mode", "--pages", "--password", "--per-page", "--assets", "--dpi", "--zoom", "--lazy", "--fonts", "--ocr", "--ocr-lang", "-j", "--parallel",
        "-v", "-q", "--page-size", "--landscape", "--portrait", "--margin", "--margins", "--header", "--header-left", "--header-right", "--footer", "--footer-left", "--footer-right",
        "--page-numbers", "--header-style", "--footer-style", "--links", "--no-outline", "--no-tags", "--profile", "--title", "--author", "--subject", "--keywords", "--language", "--date",
        "--no-compress", "--timeout", "--max-resource-mb", "--max-resources", "-", "in.pdf", "in.html", "semantic", "fixed", "inline", "files", "web", "css", "never", "A4", "1-3,5,7-", "10-", "x", "-1", "NaN",
    ];

    private static readonly string Sandbox = Path.Combine(Environment.GetEnvironmentVariable("ONEPDF_FUZZ_WORK") ?? Path.GetTempPath(), "cli-sandbox");
    private static bool s_ready;

    private static void Prepare()
    {
        if (s_ready)
        {
            return;
        }

        Directory.CreateDirectory(Sandbox);
        string pdf = Path.Combine(Sandbox, "in.pdf");
        File.WriteAllBytes(pdf, File.ReadAllBytes(Path.Combine(Repo.Root(), "testdata/generated/chrome-single-column-en.pdf")));
        File.WriteAllText(Path.Combine(Sandbox, "in.html"), "<h1>Title</h1><p>Body <a href=\"https://example.org/\">link</a></p>");
        Directory.SetCurrentDirectory(Sandbox);
        s_ready = true;
    }

    // Outputs of earlier inputs are removed so the folder stays small and each input starts from the same state.
    private static void Clean()
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(Sandbox))
        {
            string name = Path.GetFileName(entry);
            if (name is "in.pdf" or "in.html")
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, true);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    public static void Run(ReadOnlySpan<byte> data)
    {
        Prepare();
        Clean();
        var args = new List<string>();
        var literal = new StringBuilder();
        foreach (byte b in data)
        {
            if (b == 0)
            {
                Flush();
            }
            else if (b >= 0xC0)
            {
                Flush();
                args.Add(Options[(b - 0xC0) % Options.Length]);
            }
            else
            {
                literal.Append(b == '/' || b == '\\' ? '_' : (char)b);
            }
        }

        Flush();
        if (args.Count > 24)
        {
            args.RemoveRange(24, args.Count - 24);
        }

        // No option that reaches the network or a template file outside the sandbox.
        if (args.Any(static a => a is "--network" or "--allow-private" or "--root" or "--header-html" or "--footer-html"))
        {
            return;
        }

        using var stdout = new MemoryStream();
        using var stdin = new MemoryStream(data.Length > 64 ? data[..64].ToArray() : data.ToArray());
        var @out = new StringWriter();
        var err = new StringWriter();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        int code;
        try
        {
            code = OnePdf.Html.Tool.Cli.Run([.. args], stdin, stdout, @out, err, cts.Token);
        }
        catch (Exception e) when (Typed.Is(e))
        {
            throw new InvariantException("a typed exception escaped the command line instead of becoming an exit code: " + e.GetType().Name + ": " + e.Message);
        }

        if (code is not (0 or 1 or 2 or 3 or 130))
        {
            throw new InvariantException("unexpected exit code " + code);
        }

        void Flush()
        {
            if (literal.Length > 0)
            {
                args.Add(literal.ToString());
                literal.Clear();
            }
        }
    }
}

/// <summary>Finds the checkout, for seeds and fixed inputs.</summary>
internal static class Repo
{
    public static string Root()
    {
        string? env = Environment.GetEnvironmentVariable("ONEPDF_HTML_ROOT");
        if (!string.IsNullOrEmpty(env))
        {
            return env;
        }

        string? dir = Directory.GetCurrentDirectory();
        while (dir is not null && !File.Exists(Path.Combine(dir, "OnePdf.Html.slnx")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? throw new InvalidOperationException("Set ONEPDF_HTML_ROOT to the checkout.");
    }
}
