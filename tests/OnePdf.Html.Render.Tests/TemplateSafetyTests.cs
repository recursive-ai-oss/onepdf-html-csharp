using OnePdf.Html.Safety;

namespace OnePdf.Html.Render.Tests;

/// <summary>What the header and footer template sanitiser lets through, judged by the shared output-safety check.</summary>
public class TemplateSafetyTests
{
    public static TheoryData<string> Hostile() =>
    [
        "<script>alert(1)</script>",
        "<SCRIPT>alert(1)</SCRIPT><p onclick=x>t</p>",
        "<img src=x onerror=alert(1)>",
        "<div onmouseover=\"alert(1)\" ONCLICK='x' class=\"a\">t</div>",
        "<iframe src=\"http://example.org/\"></iframe><object data=x></object><embed src=y><applet code=z></applet>",
        "<iframe srcdoc=\"<script>1</script>\"></iframe>",
        "<style>body{display:none}</style><link rel=stylesheet href=a.css><meta http-equiv=refresh content=0><base href=//x/>",
        "<svg onload=alert(1)><script>1</script><foreignObject><p onclick=x>t</p></foreignObject></svg>",
        "<template><script>1</script></template>",
        "<a href=\"x\" \"onclick=\"alert(1)\">t</a>",
        "<p a\"b='c' on\"x=1 =3 onclick=2>t</p>",
        "<span class=\"pageNumber\" onclick=x>1</span><span class=\"title\"><script>1</script></span>",
        "<!--<script>1</script>--><p>t</p><![CDATA[<script>1</script>]]>",
        "<noscript><script>1</script></noscript><textarea><script>1</script></textarea><title><script>1</script></title>",
        "<p style=\"x:y\" title='\"><script>1</script>'>t</p>",
        "<a href=\"javascript:alert(1)\">t</a>",
        "&lt;script&gt;alert(1)&lt;/script&gt; &amp; <b>bold</b>",
    ];

    [Theory]
    [MemberData(nameof(Hostile))]
    public void SanitisedTemplatesHaveNoScriptEmbeddingOrHandler(string template)
    {
        string wrapped = TemplateMarkup.Wrap("center", template, "Title <b>\"x\"", "http://example.org/?a=1&b=2", "Date <i>");
        List<string> found = OutputSafety.Check("<!DOCTYPE html><html><head><title>t</title></head><body>" + wrapped + "</body></html>", 10, OutputChecks.Markup);
        Assert.True(found.Count == 0, string.Join(" | ", found) + "\n" + wrapped);
    }

    [Fact]
    public void PlaceholderValuesAreEscaped()
    {
        string wrapped = TemplateMarkup.Wrap("left", "<span class=\"title\"></span><span class=\"url\"></span><span class=\"date\"></span>",
            "<script>alert(1)</script>", "\"><img src=x onerror=alert(1)>", "</span><script>1</script>");
        Assert.DoesNotContain("<script", wrapped, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", wrapped, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", wrapped, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeeplyNestedTemplateEndsInAResultOrATypedError()
    {
        string deep = string.Concat(Enumerable.Repeat("<div>", 20_000)) + "x" + string.Concat(Enumerable.Repeat("</div>", 20_000));
        try
        {
            string wrapped = TemplateMarkup.Wrap("center", deep, null, null, null);
            Assert.DoesNotContain("<script", wrapped, StringComparison.Ordinal);
        }
        catch (Exception e) when (e is RecursiveAI.OneHtml.HtmlLimitExceededException)
        {
        }
    }

    [Theory]
    [MemberData(nameof(Hostile))]
    public void ConvertedDocumentsWithHostileTemplatesCarryNoJavaScript(string template)
    {
        var options = new HtmlToPdfOptions
        {
            Header = new HtmlHeaderFooter { Html = template },
            Footer = new HtmlHeaderFooter { Html = template },
            Margins = HtmlMargins.FromMillimeters(25),
            Compress = false,
        };
        byte[] pdf = HtmlToPdf.ConvertHtml(Support.Sections(1), options);
        using OnePdf.PdfDocument doc = OnePdf.PdfDocument.Open(pdf);
        Assert.Empty(doc.JavaScript);
        string raw = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.DoesNotContain("/JavaScript", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/JS ", raw, StringComparison.Ordinal);
    }
}
