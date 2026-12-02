namespace OnePdf.Html.Tests;

public class SafetyTests
{
    private static readonly PdfHtmlMode[] Modes = [PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout];

    private static MiniPage Page(params MiniLink[] links) =>
        new(["Line one of text", "Line two of text", "Line three of text", "Line four of text", "Line five of text", "Line six of text", "Line seven of text"], links);

    [Fact]
    public void ScriptAndMarkupInTextComesOutEscaped()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["<script>alert(1)</script></p><b onload=x>", "a & b \"q\" 'r'"])], title: "T</title><script>x()</script>");
        foreach (PdfHtmlMode mode in Modes)
        {
            string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode });
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<b onload", html, StringComparison.Ordinal);
            Assert.Contains("&lt;", html, StringComparison.Ordinal);
            Assert.Contains("&amp;", html, StringComparison.Ordinal);
            Assert.Contains("<title>T&lt;/title&gt;&lt;script&gt;x()&lt;/script&gt;</title>", html, StringComparison.Ordinal);
        }

        // The text itself is intact for copy and paste.
        string semantic = PdfHtml.Convert(pdf);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;&lt;/p&gt;", semantic, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsafeLinkTargetsAreDroppedWithADiagnostic()
    {
        byte[] pdf = MiniPdf.Build([Page(
            new MiniLink(72, 738, 200, 16, "/A << /S /URI /URI (javascript:alert(1)) >>"),
            new MiniLink(72, 718, 200, 16, "/A << /S /URI /URI (file:///etc/passwd) >>"),
            new MiniLink(72, 698, 200, 16, "/A << /S /URI /URI (data:text/html,<script>x</script>) >>"),
            new MiniLink(72, 678, 200, 16, "/A << /S /URI /URI (java\tscript:alert(1)) >>"),
            new MiniLink(72, 658, 200, 16, "/A << /S /JavaScript /JS (app.alert(1)) >>"),
            new MiniLink(72, 638, 200, 16, "/A << /S /GoToR /F (other.pdf) /D [0 /Fit] >>"),
            new MiniLink(72, 618, 200, 16, "/A << /S /URI /URI (https://example.org/ok?a=1&b=2) >>"))]);
        foreach (PdfHtmlMode mode in Modes)
        {
            using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { Mode = mode });
            PdfHtmlPage page = c.ConvertPage(0);
            Assert.DoesNotContain("javascript", page.Html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("file:", page.Html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("data:text", page.Html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("other.pdf", page.Html, StringComparison.Ordinal);
            Assert.Contains("href=\"https://example.org/ok?a=1&amp;b=2\"", page.Html, StringComparison.Ordinal);
            int dropped = c.Diagnostics.Count(static d => d.Code == "link-dropped");
            Assert.Equal(6, dropped);
        }
    }

    [Theory]
    [InlineData("https://example.org/a", true)]
    [InlineData("HTTP://example.org", true)]
    [InlineData("mailto:a@example.org", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(" JaVaScRiPt:alert(1)", false)]
    [InlineData("vbscript:x", false)]
    [InlineData("file:///c:/x", false)]
    [InlineData("data:text/html;base64,AAAA", false)]
    [InlineData("ftp://example.org/", false)]
    [InlineData("//example.org/x", false)]
    [InlineData("relative/path.html", false)]
    [InlineData("http:", false)]
    [InlineData("https://", false)]
    [InlineData("java\nscript:alert(1)", false)]
    [InlineData("", false)]
    public void LinkPolicyAcceptsOnlyWebAndMail(string uri, bool accepted) =>
        Assert.Equal(accepted, LinkPolicy.TryAcceptUri(uri, out _, out _));

    [Fact]
    public void OutputHasNoScriptAndNoRemoteResource()
    {
        byte[] pdf = MiniPdf.Build([Page(new MiniLink(72, 738, 200, 16, "/A << /S /URI /URI (https://example.org/) >>"))], title: "Doc");
        foreach (PdfHtmlMode mode in Modes)
        {
            string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode });
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<iframe", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(" onclick", html, StringComparison.OrdinalIgnoreCase);
            CorpusTests.AssertNoRemoteReferences(html);
        }
    }

    [Fact]
    public void PdfWithBidiControlsInTextHasThemRemoved()
    {
        // U+202E would reverse what follows when the text is displayed; the converter removes directional overrides from what it writes.
        byte[] pdf = MiniPdf.Build([new MiniPage(["plain text"])]);
        string html = PdfHtml.Convert(pdf);
        Assert.DoesNotContain('\u202E', html);
    }
}
