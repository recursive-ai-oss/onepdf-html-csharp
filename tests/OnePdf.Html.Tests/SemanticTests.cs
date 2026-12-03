using System.Text.RegularExpressions;
using RecursiveAI.OneHtml;

namespace OnePdf.Html.Tests;

/// <summary>The reflowing output on small generated pages: headings, lists, notes, figures, page joins and the options that change them.</summary>
public class SemanticTests
{
    private const string Sans = "Helvetica";
    private const string Bold = "Helvetica-Bold";

    // The tests read the element structure, so they set text in CSS families (no faces wrapped around runs); the web fonts have tests of their own.
    private static string Convert(byte[] pdf, PdfHtmlOptions? options = null) => PdfHtml.Convert(pdf, options ?? new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    private static string Body(string html) => html[(html.IndexOf("<body", StringComparison.Ordinal))..];

    private static void AssertParses(string html)
    {
        Document doc = Document.Parse(html, new ParseOptions { RecordErrors = true });
        Assert.Empty(doc.ParseErrors);
    }

    private static StyleText[] Article() =>
    [
        .. StylePdf.Lines(72, 720, 24, 28, Bold, "A Study of Reflow"),
        .. StylePdf.Lines(72, 680, 11, 14, Sans, "This is the first paragraph of the study. It runs over", "two lines of body text and then stops here.", ""),
        .. StylePdf.Lines(72, 640, 16, 20, Bold, "Method"),
        .. StylePdf.Lines(72, 610, 11, 14, Sans, "The second paragraph follows the heading and says", "what was done in plain words."),
    ];

    [Fact]
    public void SizeAndWeightGiveHeadingsAndParagraphs()
    {
        string html = Convert(StylePdf.Build([new StylePage(Article())]));
        Assert.Matches("<h1[^>]*>A Study of Reflow</h1>", html);
        Assert.Matches("<h2[^>]*>Method</h2>", html);
        Assert.Matches("<p[^>]*>This is the first paragraph of the study\\. It runs over two lines of body text and then stops here\\.</p>", html);
        AssertParses(html);
    }

    [Fact]
    public void OutlineEntriesBecomeHeadingsEvenInBodySize()
    {
        byte[] pdf = StylePdf.Build(
            [new StylePage([.. StylePdf.Lines(72, 720, 11, 16, Sans, "Overview", "Some text under the overview heading.", "More text follows here.")])],
            outline: [("Overview", 0)]);
        string html = Convert(pdf);
        Assert.Matches("<h1[^>]*>Overview</h1>", html);
    }

    [Fact]
    public void LineEndHyphensAreJoinedAndLinesFlowIntoOneParagraph()
    {
        byte[] pdf = StylePdf.Build([new StylePage([.. StylePdf.Lines(72, 720, 11, 14, Sans,
            "The reflow of docu-", "ments should join the broken word", "and keep the sentence whole.")])]);
        string html = Convert(pdf);
        Assert.Contains("documents should join the broken word and keep the sentence whole.", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BulletsAndNumbersMakeNestedLists()
    {
        byte[] pdf = StylePdf.Build([new StylePage([
            .. StylePdf.Lines(72, 720, 11, 16, Sans, "\u0095 first bullet", "\u0095 second bullet"),
            .. StylePdf.Lines(100, 688, 11, 16, Sans, "\u0095 nested one", "\u0095 nested two"),
            .. StylePdf.Lines(72, 656, 11, 16, Sans, "\u0095 third bullet"),
        ])]);
        string html = Convert(pdf);
        Assert.Equal(2, Regex.Count(html, "<ul[ >]"));
        Assert.Equal(5, Regex.Count(html, "<li[ >]"));
        Assert.Matches("<li[^>]*>[^<]*second bullet.*<ul", html.Replace("\n", " "));

        byte[] numbered = StylePdf.Build([new StylePage([.. StylePdf.Lines(72, 720, 11, 16, Sans, "3. third", "4. fourth", "5. fifth")])]);
        string n = Convert(numbered);
        Assert.Matches("<ol[^>]*start=\"3\"", n);
        Assert.Equal(3, Regex.Count(n, "<li[ >]"));
    }

    [Fact]
    public void SmallPrintAtTheFootIsANoteLinkedBothWays()
    {
        byte[] pdf = StylePdf.Build([new StylePage([
            .. StylePdf.Lines(72, 720, 11, 14, Sans, "The claim is made here1 and repeated in the following sentence.", "Further text keeps the paragraph going for a while."),
            .. StylePdf.Lines(72, 90, 8, 10, Sans, "1 The source of the claim, given in small print."),
        ])]);
        string html = Convert(pdf);
        Assert.Contains("doc-footnote", html, StringComparison.Ordinal);
        AssertParses(html);
    }

    [Fact]
    public void ImagesBecomeFiguresWithEmptyAltAndADiagnostic()
    {
        byte[] pdf = StylePdf.Build([new StylePage(
            [.. StylePdf.Lines(72, 720, 11, 14, Sans, "Text before the picture.")],
            [new StyleImage(72, 500, 120, 90)])]);
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions());
        using var ms = new MemoryStream();
        using (var sink = new PdfHtmlStreamSink(ms))
        {
            c.ConvertTo(sink);
        }

        string html = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        Assert.Matches("<img[^>]*alt=\"\"", html);
        Assert.Contains(c.Diagnostics, d => d.Code == "image-no-alt");
    }

    [Fact]
    public void AParagraphCutByAPageBreakIsOneParagraph()
    {
        byte[] pdf = StylePdf.Build(
        [
            new StylePage([.. StylePdf.Lines(72, 140, 11, 14, Sans, "A paragraph that starts near the foot of the first page and", "continues without a full stop,")]),
            new StylePage([.. StylePdf.Lines(72, 720, 11, 14, Sans, "carries on at the top of the second page until it ends.")]),
        ]);
        string html = Convert(pdf);
        Assert.Contains("continues without a full stop, carries on at the top of the second page until it ends.", html, StringComparison.Ordinal);
        Assert.Contains("id=\"page-1\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"page-2\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void SectionBoundariesWrapEachPage()
    {
        byte[] pdf = StylePdf.Build([new StylePage([.. StylePdf.Lines(72, 720, 11, 14, Sans, "One.")]), new StylePage([.. StylePdf.Lines(72, 720, 11, 14, Sans, "Two.")])]);
        string html = Convert(pdf, new PdfHtmlOptions { PageBoundaries = PdfHtmlPageBoundaries.Section });
        Assert.Matches("<section[^>]*id=\"page-2\"", html);
    }

    private static byte[] WithRunningHeads()
    {
        var pages = new List<StylePage>();
        for (int p = 0; p < 4; p++)
        {
            pages.Add(new StylePage([
                new StyleText(72, 760, 9, Sans, "Annual report 2026"),
                .. StylePdf.Lines(72, 700, 11, 14, Sans, $"Body text of page {p + 1} says something distinct about topic {p * 7}.", "A second line of that page."),
                new StyleText(300, 30, 9, Sans, (p + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ]));
        }

        return StylePdf.Build([.. pages]);
    }

    [Fact]
    public void RunningHeadsAreMarkedKeptOrDropped()
    {
        byte[] pdf = WithRunningHeads();
        string marked = Convert(pdf);
        Assert.Contains("doc-pageheader", marked, StringComparison.Ordinal);
        string dropped = Convert(pdf, new PdfHtmlOptions { HeadersAndFooters = PdfHtmlHeaderFooter.Drop });
        Assert.DoesNotContain("Annual report 2026", dropped, StringComparison.Ordinal);
        string kept = Convert(pdf, new PdfHtmlOptions { HeadersAndFooters = PdfHtmlHeaderFooter.Keep });
        Assert.Contains("Annual report 2026", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("doc-pageheader", kept, StringComparison.Ordinal);
    }

    [Fact]
    public void SerialAndParallelOutputAreByteIdentical()
    {
        byte[] pdf = WithRunningHeads();
        string serial = Convert(pdf, new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string parallel = Convert(pdf, new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        Assert.Equal(serial, parallel);
    }

    [Fact]
    public void ScriptAndMarkupInTextAreEscaped()
    {
        byte[] pdf = StylePdf.Build([new StylePage([.. StylePdf.Lines(72, 720, 11, 14, Sans, "<script>alert(1)</script> & more")])]);
        string html = Convert(pdf);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        AssertParses(html);
    }

    [Fact]
    public void WrappedLinesUnderABulletStayInItsItem()
    {
        byte[] pdf = StylePdf.Build([new StylePage([
            .. StylePdf.Lines(72, 720, 11, 14, Sans, "\u0095 first item that is long enough"),
            .. StylePdf.Lines(86, 706, 11, 14, Sans, "to wrap onto a second line"),
            .. StylePdf.Lines(72, 692, 11, 14, Sans, "\u0095 second item"),
        ])]);
        string html = Convert(pdf);
        Assert.Equal(2, Regex.Count(html, "<li[ >]"));
        Assert.Contains("first item that is long enough to wrap onto a second line", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoHeadingLinesOfOneSizeAreOneHeading()
    {
        byte[] pdf = StylePdf.Build([new StylePage([
            .. StylePdf.Lines(72, 720, 20, 24, Bold, "A Long Title That Needs", "Two Lines"),
            .. StylePdf.Lines(72, 660, 11, 14, Sans, "Body text of the document goes here and runs on.", "A second body line follows it."),
        ])]);
        string html = Convert(pdf);
        Assert.Equal(1, Regex.Count(html, "<h1[ >]"));
        Assert.Contains("A Long Title That Needs Two Lines", html, StringComparison.Ordinal);
    }

    // ---- committed files

    private static string Eval(params string[] parts) => Path.Combine(TestData.Root, "eval", Path.Combine(parts));

    [Fact]
    public void TaggedContinuedTableIsOneTable()
    {
        string html = Convert(File.ReadAllBytes(Eval("semantic", "continued-table.pdf")));
        Assert.Equal(1, Regex.Count(html, "<table[ >]"));
        Assert.Contains("<th", html, StringComparison.Ordinal);
        AssertParses(html);
    }

    [Theory]
    [InlineData("article.pdf")]
    [InlineData("lists.pdf")]
    [InlineData("figures.pdf")]
    [InlineData("footnotes.pdf")]
    [InlineData("columns.pdf")]
    [InlineData("report.pdf")]
    [InlineData("tables.pdf")]
    public void TaggedAndUntaggedGeneratedDocumentsParseCleanly(string name)
    {
        byte[] bytes = File.ReadAllBytes(Eval("semantic", name));
        string tagged = Convert(bytes);
        AssertParses(tagged);
        Assert.Matches("<h[1-6]", tagged);

        using PdfDocument doc = PdfDocument.Open(bytes, new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        string untagged = Convert(ms.ToArray());
        AssertParses(untagged);
        Assert.Matches("<h[1-6]", untagged);
    }

    [Fact]
    public void TaggedFootnoteElementBecomesANote()
    {
        string html = Convert(File.ReadAllBytes(Eval("semantic", "footnotes.pdf")));
        Assert.Contains("role=\"doc-footnote\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptionsThatFollowAFigureShareItsFigcaption()
    {
        string html = Convert(File.ReadAllBytes(Eval("files", "multi-column-10-gov630581.pdf")));
        Assert.Matches("<figcaption>Figure 1: Top:", html);
        Assert.DoesNotContain("<p class=\"caption\">Figure 1", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("multi-column-10-gov630581.pdf")]
    [InlineData("math-07-zen19115493.pdf")]
    [InlineData("slides-04-zen20747815.pdf")]
    [InlineData("table-08-gov294935.pdf")]
    [InlineData("report-01-gov000331.pdf")]
    public void RealTaggedFilesParseWithoutErrors(string name)
    {
        AssertParses(Convert(File.ReadAllBytes(Eval("files", name))));
    }

    [Fact]
    public void FormFieldsAreTextByDefaultAndControlsOnRequest()
    {
        byte[] bytes = File.ReadAllBytes(Eval("files", "lo-form-fields.pdf"));
        string text = Convert(bytes);
        Assert.DoesNotContain("<input", text, StringComparison.Ordinal);
        string controls = Convert(bytes, new PdfHtmlOptions { FormFields = PdfHtmlFormFields.Controls });
        Assert.Contains("<input", controls, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", controls, StringComparison.OrdinalIgnoreCase);
        AssertParses(controls);
    }

    [Theory]
    [InlineData("chrome-cjk-ja.pdf")]
    [InlineData("chrome-rtl-arabic.pdf")]
    public void CjkAndRightToLeftDocumentsConvert(string name)
    {
        string html = Convert(File.ReadAllBytes(Eval("files", name)));
        AssertParses(html);
        if (name.Contains("rtl", StringComparison.Ordinal))
        {
            Assert.Contains("dir=\"rtl\"", html, StringComparison.Ordinal);
        }
    }
}

/// <summary>Runs the OneHtml accessibility rules over the converter's output.</summary>
public class SemanticAccessibilityTests
{
    private static readonly string[] Names = ["article.pdf", "lists.pdf", "figures.pdf", "footnotes.pdf", "columns.pdf", "report.pdf", "tables.pdf", "continued-table.pdf"];

    public static TheoryData<string, bool> Cases()
    {
        var d = new TheoryData<string, bool>();
        foreach (string n in Names)
        {
            d.Add(n, true);
            d.Add(n, false);
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void OutputPassesTheStructuralRules(string name, bool tagged)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(TestData.Root, "eval", "semantic", name));
        if (!tagged)
        {
            using PdfDocument doc = PdfDocument.Open(bytes, new PdfOpenOptions { AllowEditing = true });
            doc.RemoveTags();
            using var ms = new MemoryStream();
            doc.Save(ms);
            bytes = ms.ToArray();
        }

        string html = PdfHtml.Convert(bytes);
        RecursiveAI.OneHtml.Document parsed = RecursiveAI.OneHtml.Document.Parse(html, new RecursiveAI.OneHtml.ParseOptions());
        var checker = new RecursiveAI.OneHtml.Accessibility.Validation.Checker([]);
        RecursiveAI.OneHtml.Accessibility.Validation.CheckReport report = checker.Check(parsed, new RecursiveAI.OneHtml.Accessibility.Validation.CheckOptions());
        string[] failed = [.. report.Results
            .Where(r => r.Outcome == RecursiveAI.OneHtml.Accessibility.Validation.Outcome.Failed)
            .Select(r => r.RuleId + ": " + r.Message)
            .Distinct()];
        Assert.True(failed.Length == 0, name + " (tagged=" + tagged + ")\n" + string.Join("\n", failed));
    }
}
