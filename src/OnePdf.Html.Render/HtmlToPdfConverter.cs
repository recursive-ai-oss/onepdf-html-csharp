using System.Globalization;
using OneRender;
using OneRender.Pdf;
using RecursiveAI.OneHtml;

namespace OnePdf.Html.Render;

/// <summary>
/// The low level of HTML to PDF: a configured converter that turns an <see cref="HtmlSource"/> into a PDF written to a stream. It holds
/// only its options, so one instance converts any number of inputs, from any number of threads. <see cref="HtmlToPdf"/> is the happy path
/// built on it.
/// </summary>
/// <remarks>
/// <para>
/// The work is done by OneRender: the HTML is laid out for print, cut into pages and written as a tagged PDF. The converter adds the
/// policy around it. It reads the input and decides what the document may load (see <see cref="HtmlSource"/> and
/// <see cref="HtmlNetworkOptions"/>); it fills page size, margins, running headers and footers in as an <c>@page</c> rule after the
/// document's own style sheets; it asks for an outline from the headings, link handling and the PDF/UA or PDF/A identification; and it
/// reports what was refused or approximated as <see cref="HtmlToPdfDiagnostic"/>s.
/// </para>
/// <para>No script is ever run and nothing is fetched except as the options and input allow. Equal input and options give equal bytes: the converter reads no clock and
/// derives the file's <c>/ID</c> from the title unless one is given.</para>
/// </remarks>
public sealed class HtmlToPdfConverter
{
    private const int MaxDiagnostics = 1000;

    /// <summary>Creates a converter.</summary>
    /// <param name="options">Options; null means <see cref="HtmlToPdfOptions.Default"/>.</param>
    /// <exception cref="ArgumentException">An option is inconsistent, for example a profile without tagging.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public HtmlToPdfConverter(HtmlToPdfOptions? options = null)
    {
        Options = options ?? HtmlToPdfOptions.Default;
        Options.Validate();
    }

    /// <summary>The options this converter was made with.</summary>
    public HtmlToPdfOptions Options { get; }

    /// <summary>Converts <paramref name="source"/> and writes the PDF to <paramref name="output"/>, which is left open.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="output">A writable stream. With a profile other than <see cref="HtmlPdfProfile.None"/> the file is built in memory first and written at the end.</param>
    /// <param name="cancellationToken">Cancels the conversion; what was written to <paramref name="output"/> is then incomplete.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="HtmlToPdfException">The input could not be read, a limit was reached, a profile rule is broken, or the file could not be written.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public HtmlToPdfResult Convert(HtmlSource source, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        return Run(source, output, null, cancellationToken);
    }

    /// <summary>Converts <paramref name="source"/> and returns the PDF in <see cref="HtmlToPdfResult.Bytes"/>.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="HtmlToPdfException">The conversion failed.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public HtmlToPdfResult Convert(HtmlSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var ms = new MemoryStream();
        return Run(source, ms, ms, cancellationToken);
    }

    /// <summary>Converts <paramref name="source"/> and writes the PDF to the file <paramref name="outputPath"/>. The file is written under a temporary name and moved into place when it is complete, so a failure leaves nothing behind.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="outputPath">The PDF file to create or replace.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="ArgumentException"><paramref name="outputPath"/> is empty.</exception>
    /// <exception cref="HtmlToPdfException">The conversion failed.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public HtmlToPdfResult Convert(HtmlSource source, string outputPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        string full = Path.GetFullPath(outputPath);
        string temp = full + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            HtmlToPdfResult result;
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                result = Run(source, fs, null, cancellationToken);
            }

            File.Move(temp, full, overwrite: true);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new HtmlToPdfException(HtmlToPdfFailure.Render, "The PDF could not be written to '" + outputPath + "': " + e.Message, e);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>Converts on a worker thread; see <see cref="Convert(HtmlSource, Stream, CancellationToken)"/>.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="output">A writable stream, left open.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public Task<HtmlToPdfResult> ConvertAsync(HtmlSource source, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        return Task.Run(() => Run(source, output, null, cancellationToken), cancellationToken);
    }

    /// <summary>Converts on a worker thread and returns the PDF in <see cref="HtmlToPdfResult.Bytes"/>.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public Task<HtmlToPdfResult> ConvertAsync(HtmlSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Task.Run(() => Convert(source, cancellationToken), cancellationToken);
    }

    private HtmlToPdfResult Run(HtmlSource source, Stream output, MemoryStream? capture, CancellationToken ct)
    {
        HtmlToPdfOptions o = Options;
        var diagnostics = new List<HtmlToPdfDiagnostic>();
        bool network = source.IsUrl || o.Network.Enabled;
        using var loader = new ResourceLoader(o, source.RootDirectory, network, source.IsUrl ? source.Url : null, diagnostics, ct);
        HtmlSource.Loaded input = source.Read(o, loader, ct);
        Facts facts = ReadFacts(input);

        string? title = o.Title ?? facts.Title;
        string? css = PageCss.Build(o, title, source.Url?.AbsoluteUri, out string? running);
        string html = css is null ? input.Html : Inject(input.Html, css);
        if (running is not null)
        {
            html = InjectRunning(html, running);
        }

        (double w, double h, double top, double right, double bottom, double left) = PageCss.Setup(o);
        var renderOptions = new HtmlPdfOptions
        {
            Page = new PdfPageSetup(w, h, top, right, bottom, left),
            BaseUrl = input.BaseUrl,
            Resources = loader.Load,
            Fonts = o.Fonts,
            Layout = o.Layout,
            Outline = o.Outline is { } ol ? new PdfOutlineOptions { MinLevel = ol.MinLevel, MaxLevel = ol.MaxLevel, MaxEntries = ol.MaxEntries } : null,
            Output = new PdfOutputOptions
            {
                Title = title,
                Author = o.Author ?? facts.Author,
                Subject = o.Subject ?? facts.Subject,
                Keywords = o.Keywords ?? facts.Keywords,
                Creator = o.Creator,
                CreationDate = o.CreationDate is { } d ? PdfDate(d) : null,
                Language = o.Language ?? facts.Language,
                Tagged = o.Tagged,
                Profile = o.Profile switch
                {
                    HtmlPdfProfile.PdfUA1 => PdfProfile.PdfUA1,
                    HtmlPdfProfile.PdfA2a => PdfProfile.PdfA2a,
                    HtmlPdfProfile.PdfA2aAndUA1 => PdfProfile.PdfA2aAndUA1,
                    _ => PdfProfile.None,
                },
                Compress = o.Compress,
                DocumentId = o.DocumentId,
                RasterDpi = o.RasterDpi,
                MaxPages = o.MaxPages,
                Links = o.Links switch
                {
                    HtmlLinkPolicy.All => PdfLinkPolicy.All,
                    HtmlLinkPolicy.InternalOnly => PdfLinkPolicy.InternalOnly,
                    HtmlLinkPolicy.None => PdfLinkPolicy.None,
                    _ => PdfLinkPolicy.Web,
                },
                LeaveOpen = true,
            },
        };

        try
        {
            HtmlPdfResult r = HtmlPdf.ToPdf(html, output, renderOptions, ct);
            foreach (OneRender.Diagnostic dg in r.Diagnostics)
            {
                if (diagnostics.Count < MaxDiagnostics)
                {
                    diagnostics.Add(new HtmlToPdfDiagnostic(HtmlToPdfSeverity.Warning, "render-" + dg.Kind.ToString().ToLowerInvariant(), dg.Message));
                }
            }

            return new HtmlToPdfResult(r.PageCount, diagnostics, renderOptions.Output.Title, capture?.ToArray());
        }
        catch (PdfRenderException e)
        {
            throw new HtmlToPdfException(Classify(e, o.Profile), e.Message, e);
        }
        catch (HtmlLimitExceededException e)
        {
            throw new HtmlToPdfException(HtmlToPdfFailure.Limit, "The HTML is over a parser limit: " + e.Message, e);
        }
    }

    private static HtmlToPdfFailure Classify(PdfRenderException e, HtmlPdfProfile profile)
    {
        if (profile != HtmlPdfProfile.None && e.Message.Contains("does not meet", StringComparison.Ordinal))
        {
            return HtmlToPdfFailure.ProfileViolation;
        }

        return e.Message.Contains("pages", StringComparison.Ordinal) && e.Message.Contains("more than", StringComparison.Ordinal)
            ? HtmlToPdfFailure.Limit
            : HtmlToPdfFailure.Render;
    }

    // The style goes before the last </body> so that it comes after the document's own rules and so wins over them on equal terms.
    private static string Inject(string html, string css)
    {
        string style = "<style>" + css + "</style>";
        int at = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html + style : html.Insert(at, style);
    }

    // A running element is assigned to the page of the box that follows it, so the templates go at the start of the body, where page 1 starts.
    private static string InjectRunning(string html, string markup)
    {
        int at = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            char quote = '\0';
            for (int i = at + 5; i < html.Length; i++)
            {
                char c = html[i];
                if (quote != '\0')
                {
                    quote = c == quote ? '\0' : quote;
                }
                else if (c is '"' or '\'')
                {
                    quote = c;
                }
                else if (c == '>')
                {
                    return html.Insert(i + 1, markup);
                }
            }
        }

        // No body tag: the parser puts what follows the head into the body, so the end of the head is the place.
        int head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return head >= 0 ? html.Insert(head + 7, markup) : markup + html;
    }

    private static string PdfDate(DateTimeOffset d) =>
        "D:" + d.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z";

    private readonly record struct Facts(string? Title, string? Language, string? Author, string? Subject, string? Keywords);

    private static Facts ReadFacts(HtmlSource.Loaded input)
    {
        Document doc;
        try
        {
            doc = input.Parsed ?? Document.Parse(input.Html);
        }
        catch (HtmlLimitExceededException e)
        {
            throw new HtmlToPdfException(HtmlToPdfFailure.Limit, "The HTML is over a parser limit: " + e.Message, e);
        }

        Node root = doc.DocumentElement;
        if (root.IsNull)
        {
            return default;
        }

        Node title = root.QuerySelector("title");
        return new Facts(
            Clean(title.IsNull ? null : title.TextContent),
            Clean(root.GetAttribute("lang")),
            Meta(root, "author"),
            Meta(root, "description"),
            Meta(root, "keywords"));
    }

    private static string? Meta(Node root, string name)
    {
        Node m = root.QuerySelector("meta[name=\"" + name + "\" i]");
        return m.IsNull ? null : Clean(m.GetAttribute("content"));
    }

    private static string? Clean(string? s)
    {
        if (s is null)
        {
            return null;
        }

        string t = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length == 0 ? null : t;
    }
}
