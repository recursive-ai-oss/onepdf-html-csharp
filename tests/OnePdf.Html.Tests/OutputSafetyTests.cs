using OnePdf.Html.Safety;

namespace OnePdf.Html.Tests;

/// <summary>The output-safety check itself, and the converters' output run through it with hostile input.</summary>
public class OutputSafetyTests
{
    private static string Page(string body, string head = "") => "<!DOCTYPE html><html><head><title>t</title>" + head + "</head><body>" + body + "</body></html>";

    [Fact]
    public void OrdinaryOutputPasses()
    {
        string html = Page(
            "<h1 id=\"a\">T &amp; U</h1><p>text <a href=\"https://example.org/x?a=1&amp;b=2\">w</a> <a href=\"mailto:a@example.org\">m</a> <a href=\"#page-2\">in</a> <a href=\"page-2.html\">r</a></p>" +
            "<img src=\"data:image/png;base64,AAAA\"><img src=\"assets/img-1.png\" srcset=\"assets/a.png 1x, data:image/png;base64,AAAA 2x\">" +
            "<svg><use href=\"#g\"/></svg>",
            "<style>@font-face{font-family:f;src:url(data:font/woff2;base64,AAAA)} p{background:url('data:image/png;base64,AAAA')}</style>");
        Assert.Empty(OutputSafety.Check(html));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>", "forbidden element")]
    [InlineData("<SCRIPT src=x></SCRIPT>", "forbidden element")]
    [InlineData("<iframe src=\"x\"></iframe>", "forbidden element")]
    [InlineData("<object data=\"x\"></object>", "forbidden element")]
    [InlineData("<embed src=\"x\">", "forbidden element")]
    [InlineData("<svg><script>1</script></svg>", "forbidden element")]
    [InlineData("<svg><foreignObject><p>x</p></foreignObject></svg>", "forbidden element")]
    [InlineData("<svg><set attributeName=\"href\" to=\"javascript:1\"/></svg>", "forbidden element")]
    [InlineData("<p onclick=\"x()\">t</p>", "event-handler")]
    [InlineData("<img src=\"a.png\" ONERROR=\"x()\">", "event-handler")]
    [InlineData("<svg onload=\"x()\"></svg>", "event-handler")]
    [InlineData("<p srcdoc=\"x\">t</p>", "forbidden attribute")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "scheme 'javascript'")]
    [InlineData("<a href=\" JaVa&#x09;ScRiPt:alert(1)\">x</a>", "scheme 'javascript'")]
    [InlineData("<a href=\"jav&#10;ascript:alert(1)\">x</a>", "scheme 'javascript'")]
    [InlineData("<a href=\"data:text/html,<p>x\">x</a>", "scheme 'data'")]
    [InlineData("<a href=\"file:///etc/passwd\">x</a>", "scheme 'file'")]
    [InlineData("<a href=\"vbscript:x\">x</a>", "scheme 'vbscript'")]
    [InlineData("<a href=\"//example.org/\">x</a>", "protocol-relative")]
    [InlineData("<img src=\"http://example.org/a.png\">", "scheme 'http'")]
    [InlineData("<img src=\"https://example.org/a.png\">", "scheme 'https'")]
    [InlineData("<img src=\"//example.org/a.png\">", "protocol-relative")]
    [InlineData("<img src=\"file:///etc/passwd\">", "scheme 'file'")]
    [InlineData("<img src=\"data:text/html;base64,AAAA\">", "data URL")]
    [InlineData("<img srcset=\"a.png 1x, http://example.org/b.png 2x\">", "scheme 'http'")]
    [InlineData("<video poster=\"http://example.org/p.png\"></video>", "scheme 'http'")]
    [InlineData("<svg><image href=\"https://example.org/a.png\"/></svg>", "scheme 'https'")]
    [InlineData("<p style=\"background:url(http://example.org/a.png)\">t</p>", "CSS url()")]
    [InlineData("<p style=\"background:ur&#x6c;(  'https://example.org/a.png' )\">t</p>", "CSS url()")]
    [InlineData("<p style=\"background:\\75rl(http://example.org/a.png)\">t</p>", "CSS url()")]
    [InlineData("<p style=\"width:expression(alert(1))\">t</p>", "expression(")]
    [InlineData("<p style=\"behavior:url(x.htc)\">t</p>", "behavior:")]
    [InlineData("<p style=\"-moz-binding:url(x)\">t</p>", "-moz-binding")]
    [InlineData("<p style=\"background:url(javascript:alert(1))\">t</p>", "javascript:")]
    public void HostileMarkupIsFound(string body, string expected)
    {
        List<string> found = OutputSafety.Check(Page(body));
        Assert.Contains(found, f => f.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<style>@import url(a.css);</style>", "@import")]
    [InlineData("<style>p{background:url(http://example.org/a.png)}</style>", "CSS url()")]
    [InlineData("<style>@font-face{src:url(https://example.org/f.woff2)}</style>", "CSS url()")]
    [InlineData("<style>p{background:url(data:text/html,x)}</style>", "data URL")]
    [InlineData("<link rel=\"stylesheet\" href=\"http://example.org/a.css\">", "scheme 'http'")]
    [InlineData("<base href=\"http://example.org/\">", "forbidden element")]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=http://example.org/\">", "meta refresh")]
    [InlineData("<script>1</script>", "forbidden element")]
    public void HostileHeadIsFound(string head, string expected)
    {
        List<string> found = OutputSafety.Check(Page("<p>t</p>", head));
        Assert.Contains(found, f => f.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void EscapedTextIsNotMarkup()
    {
        // Markup that arrives as escaped text is text, whatever it says.
        Assert.Empty(OutputSafety.Check(Page("<p>&lt;script&gt;alert(1)&lt;/script&gt; &lt;a href=&quot;javascript:1&quot;&gt; onclick=x</p>")));
    }

    [Fact]
    public void BrokenEscapingIsFound()
    {
        // A repeated attribute and an out-of-range character reference are tokenizer errors: output with them is not well formed.
        Assert.NotEmpty(OutputSafety.Check(Page("<p a=1 a=2>x</p>")));
        Assert.NotEmpty(OutputSafety.Check(Page("<p>&#x110000; &#0;</p>")));
    }

    [Theory]
    [InlineData("\u0001")]
    [InlineData("\u0007")]
    [InlineData("\0")]
    [InlineData("\u001B")]
    [InlineData("\f")]
    [InlineData("\u007F")]
    [InlineData("\u0085")]
    [InlineData("\uFFFF")]
    [InlineData("\uFDD0")]
    public void ControlCharactersNoncharactersAndLoneSurrogatesAreFound(string c)
    {
        Assert.NotEmpty(OutputSafety.Check(Page("<p>a" + c + "b</p>")));
        Assert.Empty(OutputSafety.Check(Page("<p>a" + c + "b</p>"), 20, OutputChecks.Output & ~OutputChecks.Characters & ~OutputChecks.WellFormed));
    }

    [Fact]
    public void LoneSurrogatesAreFound()
    {
        // Built at run time: test data holding a lone surrogate does not survive being written as UTF-8.
        foreach (char c in new[] { (char)0xD800, (char)0xDC00 })
        {
            Assert.NotEmpty(OutputSafety.Check(Page("<p>a" + c + "b</p>")));
        }
    }

    [Fact]
    public void TabsLineFeedsAndPairedSurrogatesAreFine() =>
        Assert.Empty(OutputSafety.Check(Page("<p>a\tb\nc\r\nd \U0001F600 \u00E9 \u2028</p>")));

    [Fact]
    public void MarkupOnlyProfileLeavesUrlsAlone()
    {
        string html = Page("<a href=\"javascript:1\" onclick=\"x\">a</a><img src=\"http://example.org/\">");
        List<string> found = OutputSafety.Check(html, 20, OutputChecks.Markup);
        Assert.Single(found);
        Assert.Contains("event-handler", found[0], StringComparison.Ordinal);
    }

    // ---- the converters' output, hostile PDFs

    private static readonly PdfHtmlMode[] Modes = [PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout];

    private static void AssertSafe(byte[] pdf)
    {
        foreach (PdfHtmlMode mode in Modes)
        {
            foreach (PdfHtmlFontMode fonts in new[] { PdfHtmlFontMode.WebFonts, PdfHtmlFontMode.CssFamilies })
            {
                PdfHtmlOptions o = new() { Mode = mode, Fonts = fonts };
                string html = PdfHtml.Convert(pdf, o);
                List<string> found = OutputSafety.Check(html);
                Assert.True(found.Count == 0, mode + "/" + fonts + ": " + string.Join(" | ", found));
            }
        }
    }

    [Fact]
    public void JavaScriptActionsAndUnsafeUrisProduceSafeOutput()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Click here", "or here", "and here", "and here too", "last link text", "more", "even more text"],
        [
            new MiniLink(72, 738, 200, 16, "/A << /S /JavaScript /JS (app.alert(1)) >>"),
            new MiniLink(72, 718, 200, 16, "/A << /S /URI /URI (javascript:alert(document.cookie)) >>"),
            new MiniLink(72, 698, 200, 16, "/A << /S /URI /URI (JAVASCRIPT:alert(1)) >>"),
            new MiniLink(72, 678, 200, 16, "/A << /S /URI /URI (data:text/html;base64,PHNjcmlwdD4=) >>"),
            new MiniLink(72, 658, 200, 16, "/A << /S /URI /URI (file:///etc/passwd) >>"),
            new MiniLink(72, 638, 200, 16, "/A << /S /URI /URI (\"><script>alert(1)</script>) >>"),
            new MiniLink(72, 618, 200, 16, "/A << /S /URI /URI (https://example.org/?q=\" onmouseover=\"alert(1)) >>"),
            new MiniLink(72, 598, 200, 16, "/A << /S /Launch /F (calc.exe) >>"),
            new MiniLink(72, 578, 200, 16, "/A << /S /SubmitForm /F (http://example.org/steal) >>"),
            new MiniLink(72, 558, 200, 16, "/A << /S /Named /N /Print >>"),
        ])]);
        AssertSafe(pdf);
    }

    [Fact]
    public void NamesAndTextWithMarkupProduceSafeOutput()
    {
        string[] hostile =
        [
            "<script>alert(1)</script>",
            "\"><img src=x onerror=alert(1)>",
            "</title><script>alert(1)</script>",
            "</style><script>alert(1)</script>",
            "<!-- ", "-->", "]]>", "&lt;b&gt; &amp; &#x3c;script&#x3e;",
            "javascript:alert(1)", "<svg onload=alert(1)>", "' onfocus='alert(1)",
        ];
        byte[] pdf = MiniPdf.Build(
            [new MiniPage(hostile), new MiniPage(hostile.Reverse().ToArray())],
            outline: hostile.Select(static (h, i) => (h, i % 2)).ToArray(),
            lang: "en\"><script>x</script>",
            title: "T</title><script>alert(1)</script><title>");
        AssertSafe(pdf);
    }

    [Fact]
    public void HugeStringsProduceSafeOutputOrATypedError()
    {
        string huge = string.Concat(Enumerable.Repeat("<script>alert(1)</script> & \"quoted\" ", 6000));
        byte[] pdf = MiniPdf.Build([new MiniPage([huge, new string('a', 400_000), "short"])], outline: [(huge, 0)], title: huge);
        foreach (PdfHtmlMode mode in Modes)
        {
            try
            {
                string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode });
                Assert.Empty(OutputSafety.Check(html));
            }
            catch (Exception e) when (e is OnePdf.PdfException or PdfHtmlLimitException)
            {
                // A refusal with a typed error is within the contract.
            }
        }
    }

    [Fact]
    public void GeneratedCorpusOutputPassesTheCheck()
    {
        string[] files = Directory.GetFiles(TestData.Of("generated"), "*.pdf").Order(StringComparer.Ordinal).Where(static f => new FileInfo(f).Length < 200_000).Take(40).ToArray();
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            foreach (PdfHtmlMode mode in Modes)
            {
                try
                {
                    string html = PdfHtml.Convert(file, new PdfHtmlOptions { Mode = mode, MaxDegreeOfParallelism = 1 });
                    List<string> found = OutputSafety.Check(html, 5);
                    Assert.True(found.Count == 0, Path.GetFileName(file) + " " + mode + ": " + string.Join(" | ", found));
                }
                catch (OnePdf.PdfException)
                {
                    // Encrypted files that need a password are refused; the point here is the files that convert.
                }
            }
        }
    }
}
