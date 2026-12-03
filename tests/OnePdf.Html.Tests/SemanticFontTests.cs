using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Reflowing output with the PDF's fonts as web fonts, and with CSS families instead.</summary>
public class SemanticFontTests
{
    private static byte[] Article() => File.ReadAllBytes(Path.Combine(TestData.Root, "eval", "semantic", "article.pdf"));

    private static string Text(string html)
    {
        string body = html[html.IndexOf("<body", StringComparison.Ordinal)..];
        body = Regex.Replace(body, "<style>.*?</style>", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(Regex.Replace(body, "<[^>]+>", string.Empty), "\\s+", " ").Trim();
    }

    [Fact]
    public void WebFontsAreWrittenAsSubsetsAndRunsUseThem()
    {
        string html = PdfHtml.Convert(Article(), new PdfHtmlOptions());
        Assert.Contains("@font-face{font-family:wf0;src:url(\"data:font/woff2;base64,", html, StringComparison.Ordinal);
        Assert.Matches("<h1><span class=\"wf0\">The harbour</span></h1>", html);
        Assert.Matches("<p><span class=\"wf1\">Harbour tides", html);
    }

    [Fact]
    public void TheTextIsTheExtractedTextWhicheverModeIsUsed()
    {
        string web = PdfHtml.Convert(Article(), new PdfHtmlOptions());
        string css = PdfHtml.Convert(Article(), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.Equal(Text(css), Text(web));
    }

    [Fact]
    public void ASpaceBetweenCjkAndADigitWordIsKept()
    {
        byte[] pdf = File.ReadAllBytes(Path.Combine(TestData.Root, "eval", "heldout", "h-cont-ja-rowrules-head.pdf"));
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.Contains("神戸 2", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CssFamiliesWriteNoFont()
    {
        string css = PdfHtml.Convert(Article(), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.DoesNotContain("@font-face", css, StringComparison.Ordinal);
        Assert.DoesNotContain("font/woff2", css, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingRemoteIsReferenced()
    {
        string html = PdfHtml.Convert(Article(), new PdfHtmlOptions());
        // The only addresses are the document's own link targets; no font, style or picture is fetched from anywhere.
        Assert.DoesNotMatch("url\\(\"?https?:", html);
        Assert.DoesNotMatch("@import", html);
        Assert.DoesNotMatch("<(link|script)[ >]", html);
    }

    [Fact]
    public void OutputIsIdenticalSerialAndParallel()
    {
        string a = PdfHtml.Convert(Article(), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string b = PdfHtml.Convert(Article(), new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        Assert.Equal(a, b);
    }

    [Fact]
    public void TaggedAndUntaggedFilesGetFaces()
    {
        foreach (string name in new[] { "lists.pdf", "footnotes.pdf", "tables.pdf" })
        {
            string html = PdfHtml.Convert(File.ReadAllBytes(Path.Combine(TestData.Root, "eval", "semantic", name)), new PdfHtmlOptions());
            Assert.Contains("@font-face", html, StringComparison.Ordinal);
            Assert.Matches("<span class=\"wf\\d\">", html);
        }
    }

    private static byte[] ThreePages() => StylePdf.Build(
    [
        new StylePage([.. StylePdf.Lines(72, 700, 12, 16, "Helvetica", "First page text about harbours.", "A second line of the first page.")]),
        new StylePage([.. StylePdf.Lines(72, 700, 12, 16, "Helvetica", "Second page continues with other words."), .. StylePdf.Lines(72, 600, 12, 16, "Courier", "code on page two")]),
        new StylePage([.. StylePdf.Lines(72, 700, 12, 16, "Helvetica", "Third page, same face, new letters: zq.")]),
    ]);

    [Fact]
    public void AFaceUsedOnManyPagesIsWrittenOnceInTheDocumentStyle()
    {
        string html = PdfHtml.Convert(ThreePages(), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        int head = html.IndexOf("<body", StringComparison.Ordinal);
        // Every face is declared in the head, none inside a page, and a family is declared once.
        Assert.DoesNotContain("@font-face", html[head..], StringComparison.Ordinal);
        string[] families = [.. Regex.Matches(html[..head], "@font-face\\{font-family:(wf\\d+);").Select(static m => m.Groups[1].Value)];
        Assert.NotEmpty(families);
        Assert.Equal(families.Length, families.Distinct().Count());
        // The Helvetica face carries the letters of every page: the q and z only the third page shows are in it.
        Assert.Matches("<span class=\"wf0\">[^<]*Third page", html);
    }

    [Fact]
    public void DocumentFontsDoNotDependOnTheDegree()
    {
        byte[] pdf = ThreePages();
        Assert.Equal(PdfHtml.Convert(pdf, new PdfHtmlOptions { MaxDegreeOfParallelism = 1 }), PdfHtml.Convert(pdf, new PdfHtmlOptions { MaxDegreeOfParallelism = 4 }));
    }

    [Fact]
    public void PagePerFileKeepsOneFontFilePerFace()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string output = Path.Combine(dir, "pages");
            PdfHtml.Convert(ThreePages(), output, new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files });
            string[] fonts = Directory.GetFiles(Path.Combine(output, "assets"), "font-*.woff2");
            Assert.NotEmpty(fonts);
            foreach (string page in Directory.GetFiles(output, "page-*.html"))
            {
                string html = File.ReadAllText(page);
                foreach (string f in fonts)
                {
                    Assert.Contains("assets/" + Path.GetFileName(f), html, StringComparison.Ordinal);
                }

                Assert.DoesNotContain("data:font", html, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
