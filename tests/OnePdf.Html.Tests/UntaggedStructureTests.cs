using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Structure read from layout alone: bullets drawn as shapes, hanging entries, centred title lines, the title of a slide.</summary>
public class UntaggedStructureTests
{
    private static string Convert(byte[] pdf) => PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    private static byte[] Page(string content, double width = 400, double height = 800, int rotate = 0)
    {
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Type /Page /Rotate {rotate} /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> /Contents 4 0 R >>"),
            RawPdf.Stream(string.Empty, content),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>",
        ];
        return RawPdf.Assemble(bodies);
    }

    private static string Text(double x, double y, double size, string text) =>
        string.Create(CultureInfo.InvariantCulture, $"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    // A filled disc of the given radius, as the four curves a browser draws a list marker with.
    private static string Disc(double cx, double cy, double r)
    {
        const double k = 0.5523;
        return string.Create(CultureInfo.InvariantCulture,
            $"{cx + r} {cy} m {cx + r} {cy + k * r} {cx + k * r} {cy + r} {cx} {cy + r} c {cx - k * r} {cy + r} {cx - r} {cy + k * r} {cx - r} {cy} c {cx - r} {cy - k * r} {cx - k * r} {cy - r} {cx} {cy - r} c {cx + k * r} {cy - r} {cx + r} {cy - k * r} {cx + r} {cy} c f\n");
    }

    [Fact]
    public void ABulletDrawnAsAShapeMakesAListItem()
    {
        var c = new StringBuilder();
        string[] items = ["Front end in plain script", "Storage in the browser", "Server with the standard library"];
        for (int i = 0; i < items.Length; i++)
        {
            double y = 700 - i * 16;
            c.Append(Disc(78, y + 3.5, 2));
            c.Append(Text(90, y, 11, items[i]));
        }

        string html = Convert(Page(c.ToString()));
        Assert.Matches("<ul[^>]*>", html);
        Assert.Equal(3, Regex.Count(html, "<li[ >]"));
        Assert.Matches("<li[^>]*>(<[^>]+>)*Storage in the browser", html);
    }

    [Fact]
    public void ADiscThatSitsInsideTheTextIsNotABullet()
    {
        var c = new StringBuilder();
        c.Append(Text(72, 700, 11, "A line of text with a dot far to its right"));
        c.Append(Disc(300, 703, 2));
        string html = Convert(Page(c.ToString()));
        Assert.DoesNotContain("<ul", html, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryWithIndentedLinesAfterItsFirstIsOneParagraph()
    {
        var c = new StringBuilder();
        string[][] entries =
        [
            ["Smith, J. and R. Jones. 2001. The migration of small birds across the", "northern plains in spring. Journal of Birds 12:1-9."],
            ["Lee, K. 1999. Nesting success of ground birds in grazed and ungrazed", "pastures. Journal of Birds 10:44-51."],
            ["Wong, P. and T. Ng. 2004. Counts of breeding birds along roadside routes in", "the northern states. Journal of Birds 15:100-112."],
        ];
        double y = 700;
        foreach (string[] e in entries)
        {
            c.Append(Text(72, y, 11, e[0]));
            c.Append(Text(90, y - 14, 11, e[1]));
            y -= 28;
        }

        string html = Convert(Page(c.ToString(), 460));
        Assert.Equal(3, Regex.Count(html, "<p[ >]"));
        Assert.Matches("<p[^>]*>[^<]*Smith[^<]*northern plains in spring\\.", html);
    }

    [Fact]
    public void CentredLinesOfDifferentLengthAreSeparateParagraphs()
    {
        var c = new StringBuilder();
        c.Append(Text(150, 700, 11, "Effects of management on birds"));
        c.Append(Text(190, 686, 11, "Nelson's sparrow"));
        c.Append(Text(165, 672, 11, "Prairie research centre"));
        string html = Convert(Page(c.ToString()));
        Assert.Equal(3, Regex.Count(html, "<p[ >]"));
    }

    [Fact]
    public void ASlideHasOneTitleAndItsBodyTextIsNotHeadings()
    {
        var c = new StringBuilder();
        c.Append(Text(40, 480, 28, "Results of the survey"));
        c.Append(Text(40, 400, 20, "Sharing is now mature"));
        c.Append(Text(40, 360, 20, "Preprints are climbing fast"));
        string html = Convert(Page(c.ToString(), 720, 540));
        Assert.Matches("<h2[^>]*>Results of the survey</h2>", html);
        Assert.Equal(1, Regex.Count(html, "<h[1-6][ >]"));
    }

    [Fact]
    public void ALineEndHyphenStaysInACompoundTheDocumentSpellsWithOneAndGoesFromABrokenWord()
    {
        var c = new StringBuilder();
        c.Append(Text(72, 700, 11, "The column-averaged mixing ratio and the retrieval of it are the aim of the"));
        c.Append(Text(72, 686, 11, "mission, and the column-"));
        c.Append(Text(72, 672, 11, "averaged value is read from the re-"));
        c.Append(Text(72, 658, 11, "trieval step of the processing chain."));
        string html = Convert(Page(c.ToString(), 460));
        Assert.Contains("column-averaged value", html, StringComparison.Ordinal);
        Assert.Contains("the retrieval step", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberedBodySizedLineInColourWithSomeBoldIsAHeadingOfTheDepthOfItsNumber()
    {
        var c = new StringBuilder();
        string[] body = ["A paragraph of plain black text that fills the line out to the right edge of the column", "so the page has a measure, and it goes on for a few lines so that the typical", "pitch is known and the body size is plain to see."];
        for (int i = 0; i < body.Length; i++)
        {
            c.Append(Text(72, 700 - i * 14, 11, body[i]));
        }

        c.Append("0.2 0.4 0.8 rg BT /F2 11 Tf 72 640 Td (1.2.1 Why the size matters) Tj ET\n");
        c.Append("0 g BT /F1 11 Tf 72 620 Td (More plain black text follows the numbered line and goes on.) Tj ET\n");
        string html = Convert(Page(c.ToString(), 460));
        Assert.Matches("<h3[^>]*>[^<]*(<[^>]+>)*1\\.2\\.1", html);
    }

    [Fact]
    public void ANumberedLineInBlackIsNotAHeadingBySizeOrColour()
    {
        var c = new StringBuilder();
        c.Append(Text(72, 700, 11, "A paragraph of plain black text that fills the line out to the right edge of the column"));
        c.Append(Text(72, 686, 11, "1.2.1 a numbered line in plain black"));
        string html = Convert(Page(c.ToString(), 460));
        Assert.DoesNotMatch("<h[1-6]", html);
    }

    [Fact]
    public void LetteredLabelsOnSeparatePagesAreListItems()
    {
        static StylePage P(string label, string title) => new([new StyleText(72, 700, 11, "Helvetica", label), new StyleText(100, 700, 11, "Helvetica", title), new StyleText(72, 660, 11, "Helvetica", "A body line that follows the label and says something about it in plain words.")]);
        string html = Convert(StylePdf.Build([P("a.", "Synoptic history"), P("b.", "Meteorological statistics")]));
        Assert.Equal(2, Regex.Count(html, "<li[ >]"));
    }

    private static string Bold(double x, double y, double size, string text) =>
        string.Create(CultureInfo.InvariantCulture, $"BT /F2 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Body3(double size = 11)
    {
        string[] body = ["A paragraph of plain black text that fills the line out to the right edge of the column", "so the page has a measure, and it goes on for a few lines so that the typical", "pitch is known and the body size is plain to see."];
        var c = new StringBuilder();
        for (int i = 0; i < body.Length; i++)
        {
            c.Append(Text(72, 560 - i * 14, size, body[i]));
        }

        return c.ToString();
    }

    [Fact]
    public void ANumberedSectionRanksBelowTheLargerTitleOfTheDocument()
    {
        var c = new StringBuilder(Bold(72, 740, 20, "A study of the thing"));
        c.Append(Body3());
        c.Append("0.2 0.4 0.8 rg BT /F2 11 Tf 72 620 Td (1. Background) Tj ET 0 g\n");
        c.Append(Text(72, 600, 11, "More plain black text follows the numbered line and goes on."));
        string html = Convert(Page(c.ToString(), 460));
        Assert.Matches("<h1[^>]*>[^<]*(<[^>]+>)*A study", html);
        Assert.Matches("<h2[^>]*>[^<]*(<[^>]+>)*1\\. Background", html);
    }

    [Fact]
    public void AnAddressSetInBoldAloneOnALineIsNotAHeading()
    {
        var c = new StringBuilder(Body3());
        c.Append(Bold(72, 620, 14, "https://doi.org/10.5281/zenodo.1234567"));
        c.Append(Text(72, 600, 11, "More plain black text follows and goes on."));
        string html = Convert(Page(c.ToString(), 460));
        Assert.DoesNotMatch("<h[1-6]", html);
    }

    [Fact]
    public void ABoldFieldValueAfterARegularLabelIsNotAHeading()
    {
        var c = new StringBuilder(Body3());
        c.Append("BT /F1 11 Tf 72 620 Td (Licence: ) Tj /F2 11 Tf (Creative Commons Attribution International) Tj ET\n");
        c.Append(Text(72, 600, 11, "More plain black text follows and goes on."));
        string html = Convert(Page(c.ToString(), 460));
        Assert.DoesNotMatch("<h[1-6]", html);
    }

    [Fact]
    public void ASlideTitleInTheTopBandIsAHeadingEvenWhenItIsOnlyALittleLargerThanTheBodyText()
    {
        var c = new StringBuilder();
        c.Append(Bold(40, 500, 21, "Why the results matter"));
        c.Append(Text(40, 400, 20, "Sharing is now mature"));
        c.Append(Text(40, 360, 20, "Preprints are climbing fast"));
        c.Append(Text(40, 320, 20, "Registration lags behind"));
        c.Append(Text(300, 200, 40, "83%"));
        string html = Convert(Page(c.ToString(), 720, 540));
        Assert.Matches("<h2[^>]*>(<[^>]+>)*Why the results matter", html);
        Assert.Equal(1, Regex.Count(html, "<h[1-6][ >]"));
    }

    [Fact]
    public void AWidePageShownTurnedIsNotASlideSoItsTitleKeepsItsSizeLevel()
    {
        var c = new StringBuilder(Bold(40, 700, 20, "Visits by town"));
        c.Append(Text(40, 670, 10, "The table below was compiled from the visit records of the year."));
        c.Append(Text(40, 656, 10, "It lists each town and the visits made in it during the year."));
        string html = Convert(Page(c.ToString(), 400, 800, rotate: 90));
        Assert.Matches("<h1[ >]", html);
    }

    [Fact]
    public void AHangingEntryOfTwoLinesIsOneParagraphWhenTheOtherEntriesOfThePageHang()
    {
        var c = new StringBuilder();
        string[][] entries =
        [
            ["Alpha, A. B., and C. D. Beta. 1990. A long title that fills the line to the edge of it and", "goes on for a second line, with words to the end of it and", "a third line here."],
            ["Gamma, E. F. 1991. Another long title that also fills the line out to the edge of it and", "continues on a second line, with words to the end of it and", "a third line."],
            ["Delta, G. H. 1992. A third entry with a long title that also fills the line out to the edge", "on its second line, with words to the end of it and", "third line again."],
            ["Epsilon, I. J. 1993. The two line entry with a long title that fills the line out to the edge", "of the column in two lines."],
        ];
        double y = 700;
        foreach (string[] entry in entries)
        {
            for (int i = 0; i < entry.Length; i++)
            {
                c.Append(Text(i == 0 ? 72 : 100, y, 10, entry[i]));
                y -= 12;
            }

            y -= 22;
        }

        string html = Convert(Page(c.ToString(), 460));
        Assert.Equal(4, Regex.Count(html, "<p[ >]"));
    }
}
