// Every C# block of the README and the guides, compiled; DocsSamplesTests checks that none is missing or changed and runs the ones in
// Samples (CompileOnlySamples holds the ones that would use the network or load the recognition models).
using OnePdf.Html.Ocr;
using OnePdf.Html.Render;
using OnePdf.Html;
using OnePdf;

namespace OnePdf.Html.Docs.Tests;

sealed class PageListSink : IPdfHtmlSink
{
    public PdfHtmlAssetMode AssetMode => PdfHtmlAssetMode.Files;

    public string AssetPathPrefix => "assets/";

    public string GetPageUrl(int pageIndex) => $"page-{pageIndex + 1}.html";

    public void BeginDocument(PdfHtmlDocumentShell shell) => Console.WriteLine($"Title: {shell.Title}");

    public void WritePage(PdfHtmlPage page)
    {
        Console.WriteLine($"page {page.PageIndex + 1}: {page.Width} x {page.Height} pt, {page.Html.Length} characters of HTML");
        foreach (PdfHtmlAsset asset in page.Assets)
        {
            Console.WriteLine($"  {asset.Path} ({asset.MediaType}, {asset.Data.Length} bytes)");
        }
    }

    public void EndDocument(PdfHtmlIndex index) => Console.WriteLine($"index: {index.Html.Length} characters");
}

sealed class ReportingTextSource : IPdfHtmlTextSource
{
    public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
    {
        PdfHtmlTextLayerAssessment verdict = PdfHtmlTextSources.Assess(request, cancellationToken);
        Console.WriteLine($"page {request.PageIndex + 1}: {verdict.Verdict} ({verdict.Code}): {verdict.Message}");
        return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
    }
}

static class Rendering
{
    public static Task<byte[]> RenderAsync(CancellationToken cancellationToken) =>
        HtmlToPdf.ConvertAsync(HtmlSource.FromFile("page.html"), new HtmlToPdfOptions { Title = "Async" }, cancellationToken);
}

public static class Samples
{
    public static void Readme1()
    {
        string html = PdfHtml.Convert("report.pdf");                                    // reflowing HTML, as text
        PdfHtml.Convert("report.pdf", "fixed.html",                                     // fixed-layout pages, one file
            new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        PdfHtml.Convert("report.pdf", "pages",                                          // a file per page, images and fonts as files
            new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files,
                                 PageRanges = PdfHtmlPageRanges.Parse("1-2") });
    }

    public static void Readme2()
    {
        using PdfHtmlConverter converter = PdfHtmlConverter.Open("report.pdf", new PdfHtmlOptions { Password = "secret" });
        PdfHtmlPage page = converter.ConvertPage(0);                  // one page: HTML fragment, assets, diagnostics
        using var sink = new PdfHtmlFileSink("whole.html");
        converter.ConvertTo(sink);                                    // any IPdfHtmlSink; pages arrive in order
        foreach (PdfHtmlDiagnostic d in converter.Diagnostics)
        {
            Console.WriteLine(d);                                     // repairs and dropped content
        }
    }

    public static void Readme3()
    {
        byte[] pdf = HtmlToPdf.ConvertFile("page.html");                                 // relative CSS, images and fonts load from the file's folder
        HtmlToPdf.ConvertFile("page.html", "letter.pdf", new HtmlToPdfOptions
        {
            PageSize = HtmlPageSize.Letter, Orientation = HtmlPageOrientation.Landscape, Margins = HtmlMargins.FromMillimeters(20),
            Header = new HtmlHeaderFooter { Left = "Quarterly report", Right = "<span class=\"title\"></span>" },
            Footer = HtmlHeaderFooter.PageXOfY(),                                          // "Page 3 of 12" on every page
            Profile = HtmlPdfProfile.PdfA2aAndUA1,                                          // PDF/A-2a and PDF/UA-1 in one file
        });
    }

    public static void PdfToHtml1()
    {
        string html = PdfHtml.Convert("report.pdf");                                    // reflowing HTML as text, images inline
        PdfHtml.Convert("report.pdf", "fixed.html",                                     // fixed-layout pages, one file
            new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        PdfHtmlResult result = PdfHtml.Convert("report.pdf", "pages",                   // a file per page, images and fonts as files
            new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files });
        Console.WriteLine($"{result.PageCount} pages, {result.Diagnostics.Count} diagnostics");
    }

    public static void PdfToHtml2()
    {
        using var input = File.OpenRead("report.pdf");
        string fromStream = PdfHtml.Convert(input);
        byte[] bytes = File.ReadAllBytes("report.pdf");
        string fromMemory = PdfHtml.Convert(bytes, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        using var output = File.Create("stream.html");
        PdfHtml.Convert(new MemoryStream(bytes), output);
    }

    public static void PdfToHtml3()
    {
        var semantic = new PdfHtmlOptions
        {
            Mode = PdfHtmlMode.Semantic,
            HeadersAndFooters = PdfHtmlHeaderFooter.Drop,
            PageBoundaries = PdfHtmlPageBoundaries.Section,
            FormFields = PdfHtmlFormFields.Controls,
            Annotations = false,
            Fonts = PdfHtmlFontMode.CssFamilies,
            FontMapping = PdfHtmlFontMapping.Generic,
        };
        string article = PdfHtml.Convert("report.pdf", semantic);

        var fixedLayout = new PdfHtmlOptions
        {
            Mode = PdfHtmlMode.FixedLayout,
            Zoom = 1.5,
            LazyPages = true,
            RasterDpi = 192,
            MaxRasterPixels = 1L << 25,
            Fonts = PdfHtmlFontMode.WebFonts,
        };
        PdfHtml.Convert("report.pdf", "fixed-lazy.html", fixedLayout);

        var bounded = new PdfHtmlOptions
        {
            Limits = PdfLimits.Default,
            Strict = false,
            MaxInputBytes = 256L << 20,
            MaxOutputBytesPerPage = 64L << 20,
            MaxAssetsPerPage = 1000,
            MaxDegreeOfParallelism = 2,
            Password = "user-pw",
        };
        string locked = PdfHtml.Convert("locked.pdf", bounded);
    }

    public static void PdfToHtml4()
    {
        PdfHtmlPageRanges some = PdfHtmlPageRanges.Parse("1-2,5,8-");
        IReadOnlyList<int> indices = some.Resolve(10);              // 0, 1, 4, 7, 8, 9
        PdfHtmlPageRanges explicitPages = PdfHtmlPageRanges.FromIndices([0, 2]);
        string firstAndThird = PdfHtml.Convert("report.pdf", new PdfHtmlOptions { PageRanges = explicitPages });
        Console.WriteLine($"{some} {indices.Count} {PdfHtmlPageRanges.All.Resolve(3).Count} {firstAndThird.Length}");
    }

    public static void PdfToHtml6()
    {
        using PdfHtmlConverter listing = PdfHtmlConverter.Open("report.pdf");
        listing.ConvertTo(new PageListSink());
    }

    public static void PdfToHtml7()
    {
        var cancellation = new CancellationTokenSource();
        using PdfHtmlConverter converter = PdfHtmlConverter.Open("report.pdf", new PdfHtmlOptions { PageRanges = PdfHtmlPageRanges.Parse("1-2") });
        Console.WriteLine($"{converter.PageCount} pages in the file, converting {converter.SelectedPages.Count}");
        PdfHtmlPage first = converter.ConvertPage(0, cancellation.Token);                   // images inline, links to other pages as #page-N
        PdfHtmlPage second = converter.ConvertPage(1, new PageListSink(), cancellation.Token);   // for that sink's asset mode and page URLs
        PdfHtmlDocumentShell shell = converter.CreateShell();
        string document = shell.Prefix + first.Html + second.Html + shell.Suffix;
        foreach (PdfHtmlDiagnostic diagnostic in converter.Diagnostics)
        {
            Console.WriteLine(diagnostic);                                                  // Warning: ... [link-dropped] (page 2)
        }
        Console.WriteLine($"{document.Length} {converter.Options.Mode} {converter.Document.Pages.Count}");
    }

    public static void PdfToHtml8()
    {
        using PdfHtmlConverter reader = PdfHtmlConverter.Open("report.pdf");
        PdfHtmlPageAnalysis analysis = reader.Analyze(0);
        Console.WriteLine($"{analysis.Width} x {analysis.Height} pt, {analysis.Links.Count} links");
        foreach (PdfHtmlLink link in analysis.Links)
        {
            Console.WriteLine($"{link.Bounds}: {link.Href ?? "page " + (link.TargetPage + 1)}");
        }

        foreach (PdfHtmlTextBlock block in analysis.Text.Blocks)
        {
            Console.WriteLine($"{block.Role} {block.Kind}: {string.Join(' ', block.Lines.Select(static l => l.Text))}");
        }

        foreach (PdfHtmlTable table in analysis.Tables)
        {
            Console.WriteLine($"{table.RowCount} x {table.ColumnCount} table, {table.HeaderRowCount} header rows, ruled: {table.IsRuled}");
        }
    }

    public static void PdfToHtml10()
    {
        string withSource = PdfHtml.Convert("report.pdf", new PdfHtmlOptions { TextSource = new ReportingTextSource() });
    }

    public static void PdfToHtml11()
    {
        using var ocr = new OcrTextSource(new OcrTextSourceOptions
        {
            Mode = OcrMode.Auto,
            Languages = ["en"],
            RenderDpi = 300,
            MaxConcurrentPages = 2,
        });
        string text = PdfHtml.Convert("scan.pdf", new PdfHtmlOptions { TextSource = ocr });
    }

    public static void PdfToHtml13()
    {
        try
        {
            PdfHtml.Convert("locked.pdf");
        }
        catch (PdfPasswordException)
        {
            Console.WriteLine("The document needs a password: set PdfHtmlOptions.Password.");
        }
        catch (PdfFormatException e)
        {
            Console.WriteLine($"Not a readable PDF: {e.Message}");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Cancelled.");
        }
    }

    public static void HtmlToPdf1()
    {
        byte[] pdf = HtmlToPdf.ConvertFile("page.html");                                 // relative CSS, images and fonts load from the file's folder
        HtmlToPdfResult written = HtmlToPdf.ConvertFile("page.html", "page.pdf");        // writes the file; nothing is left behind if it fails
        byte[] fromString = HtmlToPdf.ConvertHtml("<h1>Hello</h1><p>From a string.</p>");
        Console.WriteLine($"{pdf.Length} bytes, {written.PageCount} page(s), {fromString.Length} bytes from a string");
    }

    public static void HtmlToPdf2()
    {
        HtmlSource[] sources =
        [
            HtmlSource.FromFile("page.html"),
            HtmlSource.FromHtml("<html lang=\"en\"><title>Inline</title><h1>Inline</h1>"),
            HtmlSource.FromBytes(File.ReadAllBytes("page.html"), rootDirectory: Directory.GetCurrentDirectory()),
        ];
        foreach (HtmlSource source in sources)
        {
            byte[] pdf = HtmlToPdf.Convert(source);
            Console.WriteLine($"{source.Path ?? "memory"}: {pdf.Length} bytes");
        }

        using var stream = File.OpenRead("page.html");
        byte[] fromStream = HtmlToPdf.ConvertStream(stream, rootDirectory: Directory.GetCurrentDirectory());
        Console.WriteLine(fromStream.Length);
    }

    public static void HtmlToPdf4()
    {
        var options = new HtmlToPdfOptions
        {
            PageSize = HtmlPageSize.FromMillimeters(148, 210),              // A5
            Orientation = HtmlPageOrientation.Landscape,
            Margins = HtmlMargins.FromMillimeters(top: 25, right: 15, bottom: 25, left: 15),
        };
        HtmlToPdf.ConvertFile("page.html", "a5.pdf", options);

        var custom = new HtmlToPdfOptions { PageSize = new HtmlPageSize(800, 600), Margins = HtmlMargins.None };
        HtmlToPdf.ConvertFile("page.html", "slide.pdf", custom);
    }

    public static void HtmlToPdf5()
    {
        var options = new HtmlToPdfOptions
        {
            Margins = HtmlMargins.FromMillimeters(25),
            Header = new HtmlHeaderFooter { Left = "Quarterly report", Right = "<span class=\"title\"></span>", Style = "font: 9pt sans-serif; color: #444" },
            Footer = new HtmlHeaderFooter
            {
                Left = "Printed <span class=\"date\"></span>",
                Date = "2026-01-31",
                Right = "Page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span>",
            },
        };
        HtmlToPdf.ConvertFile("page.html", "with-header.pdf", options);

        var branded = new HtmlToPdfOptions
        {
            Margins = new HtmlMargins(top: 90, right: 72, bottom: 72, left: 72),
            Header = new HtmlHeaderFooter { Html = "<div style=\"display:flex;justify-content:space-between\"><b>Acme</b><span class=\"title\"></span></div>" },
            Footer = HtmlHeaderFooter.PageXOfY(),
        };
        HtmlToPdf.ConvertFile("page.html", "branded.pdf", branded);
    }

    public static void HtmlToPdf6()
    {
        var options = new HtmlToPdfOptions
        {
            Links = HtmlLinkPolicy.InternalOnly,
            Outline = new HtmlOutlineOptions { MinLevel = 1, MaxLevel = 3 },
            Title = "Quarterly report",
            Author = "Finance",
            Subject = "Results",
            Keywords = "quarterly, results",
            Language = "en-US",
            CreationDate = new DateTimeOffset(2026, 1, 31, 12, 0, 0, TimeSpan.Zero),
            Compress = false,
        };
        HtmlToPdf.ConvertFile("page.html", "metadata.pdf", options);
        HtmlToPdf.ConvertFile("page.html", "plain.pdf", new HtmlToPdfOptions { Outline = null, Tagged = false, Links = HtmlLinkPolicy.None });
    }

    public static void HtmlToPdf7()
    {
        var options = new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfA2aAndUA1, Title = "Report", Language = "en" };
        HtmlToPdf.ConvertFile("page.html", "archive.pdf", options);
    }

    public static void HtmlToPdf8()
    {
        var offline = new HtmlToPdfOptions
        {
            Resources = address => address.EndsWith("/logo.png", StringComparison.Ordinal) ? File.ReadAllBytes("page.html") : null,
            Limits = new HtmlResourceLimits { MaxResourceBytes = 8L << 20, MaxResources = 100 },
        };
        byte[] withHook = HtmlToPdf.ConvertFile("page.html", offline);
        Console.WriteLine(withHook.Length);
    }

    public static void HtmlToPdf10()
    {
        string[] files = ["page.html", "page.html"];
        IReadOnlyList<HtmlToPdfBatchItem> batch = HtmlToPdf.ConvertFiles(files, "out", new HtmlToPdfOptions { MaxDegreeOfParallelism = 2 });
        foreach (HtmlToPdfBatchItem item in batch)
        {
            Console.WriteLine(item.Succeeded
                ? $"{item.InputPath} -> {item.OutputPath}: {item.Result!.PageCount} page(s)"
                : $"{item.InputPath} failed: {item.Error!.Message}");
        }

        IReadOnlyList<HtmlToPdfBatchItem> inMemory = HtmlToPdf.ConvertAll([HtmlSource.FromHtml("<h1>One</h1>"), HtmlSource.FromHtml("<h1>Two</h1>")]);
        byte[] second = inMemory[1].Result!.Bytes!;
        Console.WriteLine(second.Length);
    }

    public static void HtmlToPdf11()
    {
        var converter = new HtmlToPdfConverter(new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfUA1, Title = "Converted", Language = "en" });
        using var output = File.Create("stream.pdf");
        HtmlToPdfResult result = converter.Convert(HtmlSource.FromFile("page.html"), output);
        Console.WriteLine($"{result.Title}: {result.PageCount} page(s)");
        HtmlToPdfResult inMemory = converter.Convert(HtmlSource.FromFile("page.html"));
        HtmlToPdfResult toFile = converter.Convert(HtmlSource.FromFile("page.html"), "converted.pdf");
        Console.WriteLine($"{inMemory.Bytes!.Length} {toFile.Diagnostics.Count} {converter.Options.Profile}");
    }

    public static void HtmlToPdf12()
    {
        try
        {
            HtmlToPdf.ConvertHtml("<p>No title and no language</p>", new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfUA1 });
        }
        catch (HtmlToPdfException e) when (e.Failure == HtmlToPdfFailure.ProfileViolation)
        {
            Console.WriteLine($"Not accessible: {e.Message}");
        }
        catch (HtmlToPdfException e)
        {
            Console.WriteLine($"{e.Failure}: {e.Message}");
        }
    }

    public static void Diagnostics1()
    {
        PdfHtmlResult result = PdfHtml.Convert("report.pdf", "diagnosed.html");
        foreach (PdfHtmlDiagnostic d in result.Diagnostics.Where(static d => d.Severity != PdfSeverity.Info))
        {
            string where = d.PageIndex < 0 ? "document" : $"page {d.PageIndex + 1}";
            Console.WriteLine($"{where}: {d.Code}: {d.Message} ({d.Source})");
        }
    }
}

public static class CompileOnlySamples
{
    public static void PdfToHtml12()
    {
        using var everything = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Always, MinWordConfidence = 0.6 });
        PdfHtml.Convert("scan.pdf", "recognised.html", new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, TextSource = everything });
    }

    public static void HtmlToPdf9()
    {
        var online = new HtmlToPdfOptions
        {
            Network = new HtmlNetworkOptions { Enabled = true, RequestTimeout = TimeSpan.FromSeconds(10), MaxRedirects = 3 },
        };
        byte[] withImages = HtmlToPdf.ConvertFile("page.html", online);                    // its https images and style sheets are fetched
        byte[] fromUrl = HtmlToPdf.ConvertUrl("https://example.org/page.html", online);    // the page and its resources are fetched
        Console.WriteLine(withImages.Length + fromUrl.Length);
    }
}
