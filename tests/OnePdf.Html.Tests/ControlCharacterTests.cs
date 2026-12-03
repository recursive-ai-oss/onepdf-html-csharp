using OnePdf.Html.Safety;
using OnePdf.Text;

namespace OnePdf.Html.Tests;

/// <summary>Characters the HTML parser rejects never reach the output, whatever the PDF's text holds.</summary>
public class ControlCharacterTests
{
    private static readonly PdfHtmlMode[] Modes = [PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout];

    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("tab\there\nand\r\nnewlines", "tab\there\nand\r\nnewlines")]
    [InlineData("a\u0007b", "a\uFFFDb")]
    [InlineData("a\0b", "a\uFFFDb")]
    [InlineData("x\u0001y\u001Fz", "x\uFFFDy\uFFFDz")]
    [InlineData("\f\u000B", "\uFFFD\uFFFD")]
    [InlineData("p\uFFFFq\uFFFEr", "p\uFFFDq\uFFFDr")]
    [InlineData("d\u007Fe\u0085f\u009Fg\u00A0h", "d\uFFFDe\uFFFDf\uFFFDg\u00A0h")]
    [InlineData("n\uFDD0o\uFDEFp\uFDF0q", "n\uFFFDo\uFFFDp\uFDF0q")]
    [InlineData("\U0001FFFE\U0010FFFF\U0002FFFE", "\uFFFD\uFFFD\uFFFD")]
    [InlineData("\U00010000\U0010FFFD \u00E9\u2028", "\U00010000\U0010FFFD \u00E9\u2028")]
    public void CleanReplacesOnlyWhatTheParserRejects(string input, string expected) => Assert.Equal(expected, HtmlBuilder.Clean(input));

    [Fact]
    public void CleanReplacesLoneSurrogatesAndKeepsPairs()
    {
        string high = ((char)0xD800).ToString();
        string low = ((char)0xDC00).ToString();
        Assert.Equal("s\uFFFDt\uFFFDu", HtmlBuilder.Clean("s" + high + "t" + low + "u"));
        Assert.Equal("\uD83D\uDE00 \uFFFD", HtmlBuilder.Clean("\uD83D\uDE00 " + high));
        Assert.Equal("\uFFFD\uD83D\uDE00", HtmlBuilder.Clean(low + "\uD83D\uDE00"));
    }

    [Fact]
    public void CleanReturnsTheSameStringWhenThereIsNothingToReplace()
    {
        string s = new string('a', 1000) + "\u00E9\U0001F600<>&\"";
        Assert.Same(s, HtmlBuilder.Clean(s));
    }

    private sealed class FixedText(params string[] words) : IPdfHtmlTextSource
    {
        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            var list = new List<PdfHtmlTextWord>();
            double x = 72;
            foreach (string w in words)
            {
                list.Add(new PdfHtmlTextWord(w, new PdfRectangle(x, 700, x + 60, 712), 12));
                x += 70;
            }

            var line = new PdfHtmlTextLine(list, new PdfRectangle(72, 700, x, 712));
            return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, [new PdfHtmlTextBlock([line], new PdfRectangle(72, 700, x, 712))]);
        }
    }

    [Fact]
    public void ATextSourceThatReturnsControlCharactersGivesCleanOutput()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Page text"])]);
        foreach (PdfHtmlMode mode in Modes)
        {
            string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode, TextSource = new FixedText("a\0b", "x\u0001y", "p\uFFFFq", "s" + (char)0xD800 + "t") });
            Assert.Empty(OutputSafety.Check(html));
            Assert.Contains("a\uFFFDb", html, StringComparison.Ordinal);
            Assert.Contains("x\uFFFDy", html, StringComparison.Ordinal);
            Assert.Contains("p\uFFFDq", html, StringComparison.Ordinal);
            Assert.Contains("s\uFFFDt", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AControlCharacterInADocumentTitleOrAttributeIsReplacedToo()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Body"])], title: "T\u0001itle", outline: [("H\u0007ead", 0)]);
        foreach (PdfHtmlMode mode in Modes)
        {
            string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = mode });
            Assert.Empty(OutputSafety.Check(html));
        }
    }

    // The file that first showed the problem: its text holds U+0007.
    [Fact]
    public void AGovernmentFileWithABellInItsTextConvertsCleanly()
    {
        string file = TestData.Of("govdocs", "966677.pdf");
        foreach (PdfHtmlMode mode in Modes)
        {
            string html = PdfHtml.Convert(file, new PdfHtmlOptions { Mode = mode, MaxDegreeOfParallelism = 1 });
            Assert.DoesNotContain('\u0007', html);
            Assert.Empty(OutputSafety.Check(html));
        }

        string semantic = PdfHtml.Convert(file, new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        Assert.Contains('\uFFFD', semantic);
    }
}
