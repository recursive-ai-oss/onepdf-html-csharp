using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// Label and value lines and contents lines, written with their tags: the converter follows the tags, so each line is one paragraph when the file's tags
/// make it one. The generated documents tag each pair or entry as one paragraph (label and value are one text with a fixed-width first part).
/// </summary>
public class TaggedKeyValueTests
{
    private static string Convert(string name) =>
        PdfHtml.Convert(File.ReadAllBytes(TestData.Of("eval", "semantic", name)), new PdfHtmlOptions());

    [Theory]
    [InlineData("n-keyvalue.pdf", 6)]
    [InlineData("n-keyvalue-plain.pdf", 5)]
    [InlineData("n-toc.pdf", 6)]
    public void EveryLineIsOneParagraphAndNoTable(string name, int paragraphs)
    {
        string html = Convert(name);
        Assert.Equal(paragraphs, Regex.Count(html, "<p[ >]"));
        Assert.Equal(1, Regex.Count(html, "<h1[ >]"));
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
    }

    [Fact]
    public void LabelAndValueShareTheirParagraph()
    {
        string html = Convert("n-keyvalue.pdf");
        Assert.Matches("<p[^>]*>(<span[^>]*>)?(<strong>)?(<span[^>]*>)?Name:.*Jan Holloway.*?</p>", html);
        Assert.Matches("<p[^>]*>.*Introduction.*?</p>", Convert("n-toc.pdf"));
    }
}
