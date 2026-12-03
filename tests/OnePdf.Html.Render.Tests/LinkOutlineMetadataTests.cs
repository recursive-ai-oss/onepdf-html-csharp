using OnePdf;

namespace OnePdf.Html.Render.Tests;

public class LinkAndOutlineTests
{
    private const string Links = """
        <!DOCTYPE html><html lang="en"><head><title>Links</title></head><body>
        <p><a href="https://example.com/a">web</a> <a href="mailto:x@example.com">mail</a> <a href="javascript:alert(1)">script</a>
        <a href="file:///etc/passwd">file</a> <a href="page2.html">relative</a> <a href="#end">internal</a></p>
        <div style="break-before:page"><h2 id="end">End</h2></div>
        </body></html>
        """;

    private static List<string> Targets(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        var result = new List<string>();
        foreach (PdfPage page in doc.Pages)
        {
            foreach (PdfAnnotation a in page.Links)
            {
                result.Add(a.Uri ?? ("page " + a.Destination?.PageIndex));
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    [Fact]
    public void ExternalAndInternalLinksAreAnnotationsByDefault()
    {
        Assert.Equal(["https://example.com/a", "mailto:x@example.com", "page 1"], Targets(HtmlToPdf.ConvertHtml(Links)));
    }

    [Fact]
    public void LinkPolicies()
    {
        Assert.Equal(["page 1"], Targets(HtmlToPdf.ConvertHtml(Links, new HtmlToPdfOptions { Links = HtmlLinkPolicy.InternalOnly })));
        Assert.Empty(Targets(HtmlToPdf.ConvertHtml(Links, new HtmlToPdfOptions { Links = HtmlLinkPolicy.None })));
        Assert.Equal(
            ["file:///etc/passwd", "https://example.com/a", "javascript:alert(1)", "mailto:x@example.com", "page 1", "page2.html"],
            Targets(HtmlToPdf.ConvertHtml(Links, new HtmlToPdfOptions { Links = HtmlLinkPolicy.All })));
    }

    [Fact]
    public void LinkRectanglesCoverTheLinkText()
    {
        using PdfDocument doc = Support.Open(HtmlToPdf.ConvertHtml(Links));
        PdfAnnotation web = doc.Pages[0].Links.First(a => a.Uri == "https://example.com/a");
        PdfRectangle word = doc.Pages[0].ExtractText().Words.First(w => w.Text == "web").Bounds;
        Assert.True(web.Rect.Left <= word.Left + 1 && web.Rect.Right >= word.Right - 1);
        Assert.True(web.Rect.Bottom <= word.Bottom + 2 && web.Rect.Top >= word.Top - 2);
    }

    private const string Chapters = """
        <!DOCTYPE html><html lang="en"><head><title>Outline</title><style>h1,h2,h3{margin:0 0 20px}section{break-after:page}</style></head><body>
        <section><h1>First</h1><p>one</p><h2>Second   level
        heading</h2><p>two</p></section>
        <section><h1>Third</h1><h3>Skipped to three</h3><h2 style="display:none">Hidden</h2></section>
        <section><h2>Starts with two</h2><h1>Back to one</h1></section>
        </body></html>
        """;

    private static List<(int Depth, string Title, int Page)> Outline(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        var got = new List<(int, string, int)>();
        var stack = new Stack<(PdfOutlineItem Item, int Depth)>();
        for (int i = doc.Outline.Count - 1; i >= 0; i--)
        {
            stack.Push((doc.Outline[i], 0));
        }

        while (stack.Count > 0)
        {
            (PdfOutlineItem item, int d) = stack.Pop();
            got.Add((d, item.Title, item.Destination?.PageIndex ?? -1));
            for (int i = item.Children.Count - 1; i >= 0; i--)
            {
                stack.Push((item.Children[i], d + 1));
            }
        }

        return got;
    }

    [Fact]
    public void OutlineMatchesTheHeadings()
    {
        Assert.Equal(
            [
                (0, "First", 0),
                (1, "Second level heading", 0),
                (0, "Third", 1),
                (1, "Skipped to three", 1),
                (1, "Starts with two", 2),
                (0, "Back to one", 2),
            ],
            Outline(HtmlToPdf.ConvertHtml(Chapters)));
    }

    [Fact]
    public void OutlineCanBeTurnedOffOrLimited()
    {
        Assert.Empty(Outline(HtmlToPdf.ConvertHtml(Chapters, new HtmlToPdfOptions { Outline = null })));
        Assert.Equal(
            [(0, "First", 0), (0, "Third", 1), (0, "Back to one", 2)],
            Outline(HtmlToPdf.ConvertHtml(Chapters, new HtmlToPdfOptions { Outline = new HtmlOutlineOptions { MaxLevel = 1 } })));
        Assert.Equal(
            [(0, "Second level heading", 0), (0, "Starts with two", 2)],
            Outline(HtmlToPdf.ConvertHtml(Chapters, new HtmlToPdfOptions { Outline = new HtmlOutlineOptions { MinLevel = 2, MaxLevel = 2 } })));
    }

    [Fact]
    public void OutlineEntriesGoToTheHeadingsPosition()
    {
        using PdfDocument doc = Support.Open(HtmlToPdf.ConvertHtml(Chapters));
        PdfDestination d = doc.Outline[1].Destination!;
        Assert.Equal(1, d.PageIndex);
    }
}

public class MetadataTests
{
    [Fact]
    public void OptionsWriteTheInfoAndLanguage()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(
            "<html><body><p>x</p></body></html>",
            new HtmlToPdfOptions
            {
                Title = "My title",
                Author = "Ann Author",
                Subject = "Subj",
                Keywords = "a, b",
                Language = "de-DE",
                Creator = "Tester",
                CreationDate = new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero),
            });
        using PdfDocument doc = Support.Open(pdf);
        Assert.Equal("My title", doc.Info.Title);
        Assert.Equal("Ann Author", doc.Info.Author);
        Assert.Equal("Subj", doc.Info.Subject);
        Assert.Equal("a, b", doc.Info.Keywords);
        Assert.Equal("Tester", doc.Info.Creator);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero), doc.Info.CreationDate);
        Assert.Equal("de-DE", doc.Catalog.GetString("Lang")?.GetText());
    }

    [Fact]
    public void MissingValuesComeFromTheHtml()
    {
        const string html = "<html lang=\"fr\"><head><title> Le  titre </title><meta name=\"Author\" content=\"Jean\"><meta name=\"description\" content=\"Un sujet\"><meta name=\"keywords\" content=\"x, y\"></head><body><p>x</p></body></html>";
        using PdfDocument doc = Support.Open(HtmlToPdf.ConvertHtml(html));
        Assert.Equal("Le titre", doc.Info.Title);
        Assert.Equal("Jean", doc.Info.Author);
        Assert.Equal("Un sujet", doc.Info.Subject);
        Assert.Equal("x, y", doc.Info.Keywords);
        Assert.Equal("fr", doc.Catalog.GetString("Lang")?.GetText());
        Assert.Null(doc.Info.CreationDate);
    }

    [Fact]
    public void OutputIsDeterministic()
    {
        string html = Support.Sections(3);
        Assert.Equal(HtmlToPdf.ConvertHtml(html), HtmlToPdf.ConvertHtml(html));
    }

    [Fact]
    public void ExplicitDocumentIdIsWritten()
    {
        byte[] id = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        byte[] a = HtmlToPdf.ConvertHtml(Support.Sections(1), new HtmlToPdfOptions { DocumentId = id });
        byte[] b = HtmlToPdf.ConvertHtml(Support.Sections(1));
        Assert.NotEqual(a, b);
    }
}

public class ProfileTests
{
    private const string Doc = """
        <!DOCTYPE html><html lang="en"><head><title>Accessible document</title><style>body{font-family:sans-serif}</style></head><body>
        <h1>Heading</h1><p>Some text with a <a href="https://example.com/">link</a>.</p>
        <ul><li>one</li><li>two</li></ul>
        <table><thead><tr><th>A</th><th>B</th></tr></thead><tbody><tr><td>1</td><td>2</td></tr></tbody></table>
        <h2>Sub</h2><p>More.</p></body></html>
        """;

    private static readonly HtmlHeaderFooter Footer = HtmlHeaderFooter.PageXOfY();

    [Fact]
    public void PdfUA1PassesVeraPdf()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(Doc, new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfUA1, Footer = Footer });
        Assert.Empty(Support.VeraPdf(pdf, "ua1"));
    }

    [Fact]
    public void PdfA2aPassesVeraPdf()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(Doc, new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfA2a, Footer = Footer });
        Assert.Empty(Support.VeraPdf(pdf, "2a"));
    }

    [Fact]
    public void BothProfilesInOneFile()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(Doc, new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfA2aAndUA1 });
        Assert.Empty(Support.VeraPdf(pdf, "2a"));
        Assert.Empty(Support.VeraPdf(pdf, "ua1"));
    }

    [Fact]
    public void ProfileWithoutATitleFailsWithTheReason()
    {
        var e = Assert.Throws<HtmlToPdfException>(() => HtmlToPdf.ConvertHtml("<html lang=\"en\"><body><p>x</p></body></html>", new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfUA1 }));
        Assert.Equal(HtmlToPdfFailure.ProfileViolation, e.Failure);
    }

    [Fact]
    public void ProfileOutputCarriesTheIdentification()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(Doc, new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfA2aAndUA1 });
        using PdfDocument doc = Support.Open(pdf);
        Assert.NotNull(doc.Xmp);
        string text = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.Contains("pdfaid", text, StringComparison.Ordinal);
    }
}
