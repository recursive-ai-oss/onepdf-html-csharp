using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// Pictures written inline are not turned into text while a page is built: the page holds a placeholder that the sink replaces with the picture's base64
/// text as it writes, a piece at a time. The text written is the text a one-piece conversion makes.
/// </summary>
public class InlineAssetTests
{
    private static byte[] Doc() => RawPdf.PagesWithPicture("first page", "second page", "third page");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(3071)]
    [InlineData(3072)]
    [InlineData(3073)]
    [InlineData(10_000)]
    public void APlaceholderIsReplacedByTheWholeBase64Text(int length)
    {
        byte[] data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            data[i] = (byte)((i * 31) + 7);
        }

        const string Nonce = "0123456789ABCDEF";
        string placeholder = InlineAssets.Placeholder(Nonce, 1);
        var inline = new InlineAssets(Nonce, [[1, 2, 3], data]);
        string template = "<img src=\"data:image/png;base64," + placeholder + "\" alt=\"x\">";
        var page = new PdfHtmlPage(0, 1, 1, template, inline, [], []);
        string expected = "<img src=\"data:image/png;base64," + Convert.ToBase64String(data) + "\" alt=\"x\">";
        Assert.Equal(expected, page.Html);
        using var w = new StringWriter();
        page.WriteHtml(w);
        Assert.Equal(expected, w.ToString());
    }

    [Fact]
    public void TextThatLooksLikeAPlaceholderButIsNotOneIsWrittenAsItIs()
    {
        var inline = new InlineAssets("0123456789ABCDEF", [[1, 2, 3]]);
        // The nonce is random per conversion, so nothing in a PDF can be taken for a placeholder; a stray nonce with a bad number just ends the scan.
        var page = new PdfHtmlPage(0, 1, 1, "<p>0123456789ABCDEFzzzzzzzz and 0123456789ABCDEF00000005</p>", inline, [], []);
        Assert.Equal("<p>0123456789ABCDEFzzzzzzzz and 0123456789ABCDEF00000005</p>", page.Html);
    }

    [Fact]
    public void AFilePerPageSinkAndTheStringApiWritePictureTextIdentically()
    {
        PdfHtmlOptions options = new() { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 };
        string text = PdfHtml.Convert(Doc(), options);
        string dir = ConverterTests.NewTempDir();
        try
        {
            string single = Path.Combine(dir, "one.html");
            PdfHtml.Convert(Doc(), single, options);
            Assert.Equal(text, File.ReadAllText(single));

            string pages = Path.Combine(dir, "pages");
            PdfHtml.Convert(Doc(), pages, new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1, Layout = PdfHtmlOutputLayout.PagePerFile });
            string p2 = File.ReadAllText(Path.Combine(pages, "page-0002.html"));
            Assert.Contains("data:image/png;base64,", p2, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(PdfHtmlMode.Semantic)]
    [InlineData(PdfHtmlMode.FixedLayout)]
    public void EveryInlinePictureIsRealBase64AndNoPlaceholderIsLeft(PdfHtmlMode mode)
    {
        string html = PdfHtml.Convert(Doc(), new PdfHtmlOptions { Mode = mode });
        MatchCollection pictures = Regex.Matches(html, "data:image/(?:png|jpeg);base64,([A-Za-z0-9+/=]*)");
        Assert.NotEmpty(pictures);
        foreach (Match m in pictures)
        {
            byte[] bytes = Convert.FromBase64String(m.Groups[1].Value);
            Assert.True(bytes.Length > 8);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
        }
    }

    [Fact]
    public void ACustomSinkReceivesThePageTextWithThePicturesInIt()
    {
        var sink = new Collecting();
        using PdfHtmlConverter c = PdfHtmlConverter.Open(Doc(), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        c.ConvertTo(sink);
        Assert.Equal(3, sink.Pages.Count);
        Assert.All(sink.Pages, static h => Assert.Matches("src=\"data:image/png;base64,[A-Za-z0-9+/=]{20,}\"", h));
    }

    private sealed class Collecting : IPdfHtmlSink
    {
        internal List<string> Pages { get; } = [];

        public PdfHtmlAssetMode AssetMode => PdfHtmlAssetMode.Inline;

        public string AssetPathPrefix => string.Empty;

        public string GetPageUrl(int pageIndex) => "#page-" + (pageIndex + 1);

        public void BeginDocument(PdfHtmlDocumentShell shell)
        {
        }

        public void WritePage(PdfHtmlPage page) => Pages.Add(page.Html);

        public void EndDocument(PdfHtmlIndex index)
        {
        }
    }

    [Fact]
    public void PicturesBeyondTheBudgetWaitForTheOnesBeforeThem()
    {
        var budget = new ImageBudget(1000);
        ImageBudget.Lease first = budget.Enter(600, CancellationToken.None);
        using var started = new ManualResetEventSlim();
        bool second = false;
        var t = Task.Run(() =>
        {
            started.Set();
            using ImageBudget.Lease l = budget.Enter(600, CancellationToken.None);
            second = true;
        });
        started.Wait();
        Thread.Sleep(200);
        Assert.False(second);
        first.Dispose();
        Assert.True(t.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(second);
    }

    [Fact]
    public void APictureLargerThanTheWholeBudgetRunsAloneAndASmallOneRunsBesideOthers()
    {
        var budget = new ImageBudget(1000);
        using (budget.Enter(5000, CancellationToken.None))
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            // Nothing else fits beside it: a cancelled wait ends with the cancellation.
            Assert.Throws<OperationCanceledException>(() => budget.Enter(1, cts.Token));
        }

        using ImageBudget.Lease a = budget.Enter(300, CancellationToken.None);
        using ImageBudget.Lease b = budget.Enter(300, CancellationToken.None);
    }
}
