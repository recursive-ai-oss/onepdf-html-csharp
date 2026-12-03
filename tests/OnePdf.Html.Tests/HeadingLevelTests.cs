using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Heading levels read from sizes alone: close sizes stay the levels the page shows, and a size set on one line is no level.</summary>
public class HeadingLevelTests
{
    private static string Convert(byte[] pdf) => PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    private static readonly string[] Prose =
    [
        "A paragraph of plain running text that fills the line out to the right edge of the column so that the page",
        "has a measure, and it goes on for a good number of lines so that the pitch of the lines is known and the",
        "document has a body size that the rules can compare with; the words keep on coming in this way for a",
        "while, because a wrapped paragraph reaches the right edge on most of its lines and only the last one stops",
        "short of it, which is what the measure of the document is taken from when the page is read.",
    ];

    // A page with a heading, its text, a second heading and its text.
    private static StylePage Page(string head1, double size1, string head2, double size2, params StyleText[] more)
    {
        List<StyleText> t =
        [
            new(72, 700, size1, "Helvetica-Bold", head1),
            .. StylePdf.Lines(72, 676, 10, 12, "Helvetica", Prose),
            new(72, 560, size2, "Helvetica-Bold", head2),
            .. StylePdf.Lines(72, 538, 10, 12, "Helvetica", Prose),
            .. more,
        ];
        return new StylePage([.. t]);
    }

    private static string Level(string html, string text)
    {
        Match m = Regex.Match(html, "<h([1-6])[^>]*>(?:<[^>]+>)*" + Regex.Escape(text));
        return m.Success ? m.Groups[1].Value : "none";
    }

    [Fact]
    public void SizesOfAClearLadderStayApartWhenTheStepsBetweenThemAreSmall()
    {
        // 14 and 13 pt are one level, 12 pt is the next: chaining the steps of under a tenth would have put all three into one level.
        byte[] pdf = StylePdf.Build(
        [
            Page("Overview of the programme", 24, "Aims of the work", 14),
            Page("Background to the aims", 13, "Method of the study", 12),
            Page("Sources of the data", 12, "Scope of the survey", 14),
        ]);
        string html = Convert(pdf);
        string top = Level(html, "Overview of the programme");
        string aims = Level(html, "Aims of the work");
        string background = Level(html, "Background to the aims");
        string method = Level(html, "Method of the study");
        Assert.Equal("1", top);
        Assert.Equal(aims, background);
        Assert.NotEqual(aims, method);
        Assert.Equal(method, Level(html, "Sources of the data"));
    }

    [Fact]
    public void ASizeSetOnASingleLineOfALongDocumentIsNotALevel()
    {
        // One 16 pt sidebar title in five pages; the 14 pt headings that recur are the second level, the 12 pt ones the third.
        var pages = new List<StylePage>
        {
            Page("The first chapter title", 24, "Aims of the work", 14),
            Page("The sidebar title", 16, "Scope of the survey", 14),
            Page("Method of the study", 12, "Sources of the data", 12),
            Page("Results of the study", 12, "Limits of the data", 12),
            Page("Further reading", 14, "Notes on the data", 12),
        };
        string html = Convert(StylePdf.Build([.. pages]));
        Assert.Equal("2", Level(html, "Aims of the work"));
        Assert.Equal("2", Level(html, "Scope of the survey"));
        Assert.Equal("3", Level(html, "Method of the study"));
    }
}
