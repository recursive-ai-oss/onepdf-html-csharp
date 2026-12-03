namespace OnePdf.Html.Tests;

public class ConverterTests
{
    private static byte[] ThreePages() => MiniPdf.Build(
    [
        new MiniPage(["Chapter One", "Alpha beta gamma delta.", "Epsilon zeta eta theta."], [new MiniLink(72, 720, 100, 20, "/Dest [{P1} /Fit]")]),
        new MiniPage(["Chapter Two", "Iota kappa lambda mu."], [new MiniLink(72, 720, 100, 20, "/Dest [{P0} /Fit]")]),
        new MiniPage(["Chapter Three", "Nu xi omicron pi."]),
    ], outline: [("Chapter One", 0), ("Chapter Two", 1), ("Chapter Three", 2)], lang: "en-GB", title: "Three chapters");

    [Fact]
    public void SemanticOutputHasHeadingsLinksLanguageAndMetadata()
    {
        string html = PdfHtml.Convert(ThreePages(), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.Contains("<html lang=\"en-GB\">", html, StringComparison.Ordinal);
        Assert.Contains("<title>Three chapters</title>", html, StringComparison.Ordinal);
        Assert.Matches("<h1[^>]*>(<a [^>]*>)?Chapter One(</a>)?</h1>", html);
        Assert.Matches("<h1[^>]*>Chapter Three</h1>", html);
        Assert.Contains("href=\"#page-2\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"#page-1\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"page-3\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PageRangeSelectsPages()
    {
        string html = PdfHtml.Convert(ThreePages(), new PdfHtmlOptions { PageRanges = PdfHtmlPageRanges.Parse("2-3") });
        Assert.DoesNotContain("id=\"page-1\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"page-2\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"page-3\"", html, StringComparison.Ordinal);
        // Page 2 links back to page 1, which is not converted: the link is dropped.
        Assert.DoesNotContain("href=\"#page-1\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PageRangesBeyondTheDocumentAreIgnoredWithADiagnostic()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ThreePages(), new PdfHtmlOptions { PageRanges = PdfHtmlPageRanges.Parse("3-9") });
        using var ms = new MemoryStream();
        using (var sink = new PdfHtmlStreamSink(ms))
        {
            c.ConvertTo(sink);
        }

        Assert.Equal([2], c.SelectedPages);
        Assert.Contains(c.Diagnostics, static d => d.Code == "pages-out-of-range");
    }

    [Theory]
    [InlineData("1-3,7,10-", "1-3,7,10-")]
    [InlineData("-2", "1-2")]
    [InlineData("5", "5")]
    public void PageRangesParse(string text, string expected) => Assert.Equal(expected, PdfHtmlPageRanges.Parse(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("3-1")]
    [InlineData("a")]
    [InlineData("1,,2")]
    [InlineData("-")]
    public void BadPageRangesAreRejected(string text) => Assert.Throws<ArgumentException>(() => PdfHtmlPageRanges.Parse(text));

    [Fact]
    public void ResolveIsAscendingAndUnique() =>
        Assert.Equal([0, 1, 2, 5], PdfHtmlPageRanges.Parse("3,1-2,2-3,6,20-").Resolve(6));

    [Fact]
    public void SerialAndParallelOutputAreByteIdentical()
    {
        string path = TestData.Of("realworld", Directory.EnumerateFiles(TestData.Of("realworld"), "report-*.pdf").Select(Path.GetFileName).Order(StringComparer.Ordinal).First()!);
        foreach (PdfHtmlMode mode in new[] { PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout })
        {
            PdfHtmlPageRanges pages = PdfHtmlPageRanges.Parse("1-6");
            string serial = PdfHtml.Convert(path, new PdfHtmlOptions { Mode = mode, PageRanges = pages, MaxDegreeOfParallelism = 1 });
            string parallel = PdfHtml.Convert(path, new PdfHtmlOptions { Mode = mode, PageRanges = pages, MaxDegreeOfParallelism = 8 });
            Assert.Equal(serial, parallel);
            Assert.Equal(serial, PdfHtml.Convert(path, new PdfHtmlOptions { Mode = mode, PageRanges = pages, MaxDegreeOfParallelism = 8 }));
        }
    }

    [Fact]
    public void PagesReachTheSinkInOrderAtAnyDegree()
    {
        byte[] pdf = ThreePages();
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        var sink = new RecordingSink();
        c.ConvertTo(sink);
        Assert.Equal([0, 1, 2], sink.Pages);
        Assert.True(sink.Began && sink.Ended);
    }

    [Fact]
    public void CancelledTokenStopsTheConversion()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PdfHtml.Convert(ThreePages(), cancellationToken: cts.Token));
    }

    [Fact]
    public void CancellingBetweenPagesStopsTheConversionAndRemovesTheFiles()
    {
        string dir = NewTempDir();
        try
        {
            string output = Path.Combine(dir, "out.html");
            using var cts = new CancellationTokenSource();
            using PdfHtmlConverter c = PdfHtmlConverter.Open(ThreePages(), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
            var sink = new RecordingSink { AfterPage = cts.Cancel };
            Assert.ThrowsAny<OperationCanceledException>(() => c.ConvertTo(sink, cts.Token));
            Assert.Equal([0], sink.Pages);

            Assert.ThrowsAny<OperationCanceledException>(() =>
            {
                using var cts2 = new CancellationTokenSource();
                cts2.Cancel();
                PdfHtml.Convert(ThreePages(), output, cancellationToken: cts2.Token);
            });
            Assert.False(File.Exists(output));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TextSourceCanSupplyRecognizedText()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["original text"])]);
        foreach (PdfHtmlMode mode in new[] { PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout })
        {
            string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode, TextSource = new FixedTextSource("recognised words") });
            Assert.Contains("recognised", html, StringComparison.Ordinal);
            Assert.DoesNotContain("original", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OcrSourceKeepsAUsableTextLayerAndLeavesABlankPageAlone()
    {
        var ocr = new Ocr.OcrTextSource();
        string html = PdfHtml.Convert(MiniPdf.Build([new MiniPage(["has text"])]), new PdfHtmlOptions { TextSource = ocr });
        Assert.Contains("has text", html, StringComparison.Ordinal);

        byte[] blank = MiniPdf.Build([new MiniPage([])]);
        using PdfHtmlConverter c = PdfHtmlConverter.Open(blank, new PdfHtmlOptions { TextSource = ocr });
        c.ConvertPage(0);
        Assert.DoesNotContain(c.Diagnostics, static d => d.Code.StartsWith("ocr", StringComparison.Ordinal));
    }

    [Fact]
    public void OutputLimitsEmptyThePageAndReport()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["some text on the page"]), new MiniPage(["more"])]);
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { MaxOutputBytesPerPage = 20 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Contains("data-error", p.Html, StringComparison.Ordinal);
        Assert.Contains(p.Diagnostics, static d => d.Code == "page-failed" && d.Severity == PdfSeverity.Error);
    }

    [Fact]
    public void AssetLimitLeavesOutThePicture()
    {
        byte[] pdf = RawPdf.PagesWithPicture("text");
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxAssetsPerPage = 0 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.DoesNotContain("data:image", p.Html, StringComparison.Ordinal);
        Assert.Contains(p.Diagnostics, static d => d.Code == "asset-limit");
        Assert.Contains("text", p.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void RastersAreReducedToTheirPixelBudget()
    {
        // A function-based shading is drawn from the page picture, whose size the budget limits.
        byte[] pdf = RawPdf.Build("/S1 sh", "/Shading << /S1 << /ShadingType 1 /ColorSpace /DeviceRGB /Domain [0 1 0 1] /Matrix [200 0 0 200 0 0] /Function 5 0 R >> >>", 200, 200,
            RawPdf.Stream("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1]", "{ 2 copy mul }"));
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxRasterPixels = 50_000 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Contains(p.Diagnostics, static d => d.Code == "raster-reduced");
    }

    [Fact]
    public void InvalidOptionsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfHtmlConverter.Open(ThreePages(), new PdfHtmlOptions { Zoom = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfHtmlConverter.Open(ThreePages(), new PdfHtmlOptions { RasterDpi = 5000 }));
    }

    internal static string NewTempDir()
    {
        string dir = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), "onepdf-html-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed class FixedTextSource(string text) : IPdfHtmlTextSource
    {
        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            var rect = new PdfRectangle(72, 700, 300, 720);
            var words = text.Split(' ').Select((w, i) => new PdfHtmlTextWord(w, new PdfRectangle(72 + (i * 80), 700, 140 + (i * 80), 720), 14)).ToArray();
            return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, [new PdfHtmlTextBlock([new PdfHtmlTextLine(words, rect)], rect)]);
        }
    }

    private sealed class RecordingSink : IPdfHtmlSink
    {
        internal List<int> Pages { get; } = [];

        internal bool Began { get; private set; }

        internal bool Ended { get; private set; }

        internal Action? AfterPage { get; init; }

        public PdfHtmlAssetMode AssetMode => PdfHtmlAssetMode.Inline;

        public string AssetPathPrefix => string.Empty;

        public string GetPageUrl(int pageIndex) => "#page-" + (pageIndex + 1);

        public void BeginDocument(PdfHtmlDocumentShell shell) => Began = true;

        public void WritePage(PdfHtmlPage page)
        {
            Pages.Add(page.PageIndex);
            AfterPage?.Invoke();
        }

        public void EndDocument(PdfHtmlIndex index) => Ended = true;
    }
}
