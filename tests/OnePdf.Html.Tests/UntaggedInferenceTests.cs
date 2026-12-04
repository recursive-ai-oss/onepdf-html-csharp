using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>What the reflowing output infers on a page with no structure tree: labels the text layer set apart, line ends that are meant, lists that run over a column, drawings made of paths, curved text.</summary>
public class UntaggedInferenceTests
{
    private const string Sans = "Helvetica";
    private const string Serif = "Times-Roman";

    private static string Convert(byte[] pdf) => PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    private static StyleText[] Body(double top) =>
        [.. StylePdf.Lines(72, top, 11, 14, Sans, "A body paragraph that fills the line out to the right edge of the column so", "the page has a measure to compare a short line against, and it goes on and on", "for a few lines so that the typical pitch and the column edge are known.")];

    [Fact]
    public void ACaptionLabelThatIsABlockOfItsOwnJoinsItsText()
    {
        StyleText[] page =
        [
            .. Body(700),
            new StyleText(72, 500, 12, Sans, "Figure 2."),
            new StyleText(150, 500, 12, Sans, "Selected wind observations for the storm."),
        ];
        string html = Convert(StylePdf.Build([new StylePage(page)]));
        Assert.Matches("<p[^>]*>Figure 2\\. Selected wind observations for the storm\\.</p>", html);
    }

    [Fact]
    public void ARaisedNoteLabelOpensItsNoteAndEachNoteIsAParagraph()
    {
        StyleText[] page =
        [
            .. Body(700),
            new StyleText(72, 507, 8, Sans, "a"),
            new StyleText(81.6, 500, 12, Sans, "Date/time is for sustained wind."),
            new StyleText(72, 493, 8, Sans, "b"),
            new StyleText(82, 486, 12, Sans, "Except as noted, periods are ten minutes."),
        ];
        string html = Convert(StylePdf.Build([new StylePage(page)]));
        Assert.Matches("<p[^>]*><sup>a</sup> Date/time is for sustained wind\\.</p>", html);
        Assert.Matches("<p[^>]*><sup>b</sup> Except as noted, periods are ten minutes\\.</p>", html);
    }

    [Fact]
    public void ShortLinesOfATitleBlockAreParagraphsOfTheirOwn()
    {
        StyleText[] page =
        [
            .. Body(700),
            new StyleText(72, 560, 11, Sans, "Annual report"),
            new StyleText(72, 546, 11, Sans, "Harbour Authority"),
            new StyleText(72, 532, 11, Sans, "Statement of the accounts for the year 2026"),
        ];
        string html = Convert(StylePdf.Build([new StylePage(page)]));
        Assert.Matches("<p[^>]*>Annual report</p>", html);
        Assert.Matches("<p[^>]*>Harbour Authority</p>", html);
        Assert.Matches("<p[^>]*>Statement of the accounts for the year 2026</p>", html);
    }

    [Fact]
    public void LinesOfAWrappedParagraphStayOneParagraph()
    {
        string html = Convert(StylePdf.Build([new StylePage([.. Body(700)])]));
        Assert.Equal(1, Regex.Count(html, "<p[ >]"));
    }

    private static byte[] ChartPage()
    {
        var content = new StringBuilder();
        content.Append("BT /F1 11 Tf 72 700 Td (A paragraph above the chart that says what it shows.) Tj ET\n");
        // Eight slanted strokes: the line of a chart.
        content.Append("1 w 0 0 1 RG\n");
        for (int i = 0; i < 8; i++)
        {
            int x = 100 + i * 20;
            content.Append($"{x} 400 m {x + 18} {430 + (i % 3) * 12} l S\n");
        }

        content.Append("0 G 100 395 m 270 395 l S 100 395 m 100 470 l S\n");
        content.Append("BT /F1 9 Tf 100 380 Td (Wind) Tj ET BT /F1 9 Tf 200 380 Td (Time) Tj ET BT /F1 9 Tf 82 440 Td (kt) Tj ET\n");
        content.Append("BT /F1 11 Tf 72 360 Td (Figure 1. Wind speed in the storm.) Tj ET\n");
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            RawPdf.Stream(string.Empty, content.ToString()),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        return RawPdf.Assemble(bodies);
    }

    [Fact]
    public void ADrawingMadeOfPathsIsAPictureWhoseLabelsStayAsHiddenText()
    {
        string html = Convert(ChartPage());
        Assert.Matches("<figure role=\"img\" aria-label=\"Figure 1\\. Wind speed in the storm\\.\"><img src=\"data:image/png;base64,", html);
        Assert.Matches("<span class=\"figure-text\">[^<]*Wind[^<]*Time[^<]*</span>", html);
        // The labels are not paragraphs of their own, and the caption is the figure's.
        Assert.DoesNotMatch("<p[^>]*>Wind", html);
        Assert.Matches("<figcaption>Figure 1\\. Wind speed in the storm\\.</figcaption>", html);
    }

    [Fact]
    public void ARunningFootReachedByADrawingIsWrittenOnceAsFurnitureNotAlsoAsTheDrawingsHiddenText()
    {
        // Three pages, each with a chart whose box reaches the foot line "Annual report 2014 N" (digits differ, so the line repeats as furniture).
        var bodies = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 5 0 R 7 0 R] /Count 3 >>" };
        for (int p = 0; p < 3; p++)
        {
            var content = new StringBuilder();
            content.Append("BT /F1 11 Tf 72 700 Td (A paragraph above the chart that says what it shows.) Tj ET\n1 w 0 0 1 RG\n");
            for (int i = 0; i < 8; i++)
            {
                int x = 100 + i * 20;
                content.Append($"{x} 30 m {x + 18} {60 + (i % 3) * 12} l S\n");
            }

            content.Append("BT /F1 9 Tf 100 40 Td (Annual report 2014 " + (p + 1) + ") Tj ET\n");
            bodies.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 9 0 R >> >> /Contents {4 + (p * 2)} 0 R >>");
            bodies.Add(RawPdf.Stream(string.Empty, content.ToString()));
        }

        // Objects 3, 5, 7 are the pages and 4, 6, 8 their streams: the list above was built page first, so reorder to that numbering.
        var ordered = new List<string> { bodies[0], bodies[1], bodies[2], bodies[3], bodies[4], bodies[5], bodies[6], bodies[7], "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>" };
        string html = Convert(RawPdf.Assemble(ordered));
        Assert.Equal(3, Regex.Count(html, "Annual report 2014"));
        Assert.DoesNotMatch("<span class=\"figure-text\">[^<]*Annual report", html);
    }

    [Fact]
    public void ADrawingIsNotACutWhenItsPageIsTextAndRules()
    {
        var content = new StringBuilder("BT /F1 11 Tf 72 700 Td (Some text.) Tj ET\n0.5 w\n");
        for (int i = 0; i < 12; i++)
        {
            content.Append($"72 {600 - i * 14} m 300 {600 - i * 14} l S\n");
        }

        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            RawPdf.Stream(string.Empty, content.ToString()),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        Assert.DoesNotContain("<figure", Convert(RawPdf.Assemble(bodies)), StringComparison.Ordinal);
    }

    [Fact]
    public void AListItemCutAtTheEndOfAColumnGoesOnAtTheTopOfTheNext()
    {
        var texts = new List<StyleText>();
        // Left column: a bullet list whose last item stops in the middle of a sentence at the bottom.
        texts.AddRange(StylePdf.Lines(72, 700, 11, 14, Sans, "1. First item of the list, complete.", "2. Second item of the list, complete.", "3. Third item that is cut off at the foot of the"));
        // Right column: its first words carry the sentence on.
        texts.AddRange(StylePdf.Lines(300, 700, 11, 14, Sans, "column and ends at the top of the next one."));
        string html = Convert(StylePdf.Build([new StylePage([.. texts])]));
        Assert.Matches("<li[^>]*>Third item that is cut off at the foot of the column and ends at the top of the next one\\.</li>", html);
    }

    [Fact]
    public void TextSetAlongACurveIsDecorationNotAParagraph()
    {
        // Three scraps of one line, each turned a little more, standing side by side at about the same height.
        var content = new StringBuilder();
        content.Append("BT /F1 11 Tf 72 700 Td (A body paragraph with enough words to read as the body of the page and no more.) Tj ET\n");
        content.Append("BT /F1 9 Tf 0.996 0.087 -0.087 0.996 300 600 Tm (Guide to) Tj ET\n");
        content.Append("BT /F1 9 Tf 0.985 0.174 -0.174 0.985 220 596 Tm (resources) Tj ET\n");
        content.Append("BT /F1 9 Tf 0.966 0.259 -0.259 0.966 130 590 Tm (and tools) Tj ET\n");
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            RawPdf.Stream(string.Empty, content.ToString()),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        string html = Convert(RawPdf.Assemble(bodies));
        Assert.Matches("aria-hidden=\"true\"", html);
        Assert.Contains("Guide to", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ATwoColumnListOfShortEntriesIsReadDownEachColumnOneParagraphPerEntry()
    {
        string[] left = ["American Bittern", "Mountain Plover", "Marbled Godwit", "Long-billed Curlew", "Willet"];
        string[] right = ["Grasshopper Sparrow", "Baird\u2019s Sparrow", "Henslow\u2019s Sparrow", "Vesper Sparrow", "Field Sparrow"];
        var texts = new List<StyleText>(Body(700));
        for (int i = 0; i < left.Length; i++)
        {
            texts.Add(new StyleText(72, 600 - i * 14, 11, Sans, left[i]));
            texts.Add(new StyleText(300, 600 - i * 14, 11, Sans, right[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. texts])]));
        Assert.Matches("<p[^>]*>Mountain Plover</p>", html);
        Assert.Matches("<p[^>]*>Vesper Sparrow</p>", html);
        Assert.True(html.IndexOf("Willet", StringComparison.Ordinal) < html.IndexOf("Grasshopper Sparrow", StringComparison.Ordinal));
    }

    [Fact]
    public void TitlesWithPageNumbersAreRowsNotColumns()
    {
        string[] titles = ["Introduction", "The harbour", "Early records", "Later records"];
        string[] pages = ["3", "5", "9", "14"];
        var texts = new List<StyleText>(Body(700));
        for (int i = 0; i < titles.Length; i++)
        {
            texts.Add(new StyleText(72, 600 - i * 14, 11, Sans, titles[i]));
            texts.Add(new StyleText(i < 3 ? 400 : 394, 600 - i * 14, 11, Sans, pages[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. texts])]));
        Assert.Matches("Introduction 3", html);
        Assert.Matches("Later records 14", html);
    }

    [Fact]
    public void ALabelAndItsValueInSeparateBlocksAreNotSplitIntoColumns()
    {
        var texts = new List<StyleText>(Body(700));
        string[] keys = ["Name", "Vessel", "Berth"];
        string[] values = ["Jan Holloway", "Marguerite", "North pier"];
        for (int i = 0; i < keys.Length; i++)
        {
            texts.Add(new StyleText(72, 600 - i * 24, 11, Sans, keys[i]));
            texts.Add(new StyleText(200, 600 - i * 24, 11, Sans, values[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. texts])]));
        Assert.Matches("<p[^>]*>Name Jan Holloway</p>", html);
    }
}
