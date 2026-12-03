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
        Assert.Contains("@font-face{font-family:s1f0;src:url(\"data:font/woff2;base64,", html, StringComparison.Ordinal);
        Assert.Matches("<h1><span class=\"s1f0\">The harbour</span></h1>", html);
        Assert.Matches("<p><span class=\"s1f1\">Harbour tides", html);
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
            Assert.Matches("<span class=\"s1f\\d\">", html);
        }
    }
}
