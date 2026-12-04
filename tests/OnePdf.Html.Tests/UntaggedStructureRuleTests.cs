using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// Lists, captions, titles and columns read from layout alone, where the text layer cuts a visual unit into several blocks: nested bullets set in two
/// sizes, a list item's wrapped end, a chart title beside a list, two columns read across, a caption away from its picture.
/// </summary>
public class UntaggedStructureRuleTests
{
    private static string Convert(byte[] pdf) => PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    private static readonly string[] Prose =
    [
        "A paragraph of plain running text that fills the line out to the right edge of the column so that the page",
        "has a measure, and it goes on for a good number of lines so that the pitch of the lines is known and the",
        "document has a body size that the rules can compare with; the words keep on coming in this way for a",
        "while, because a wrapped paragraph reaches the right edge on most of its lines and only the last one stops",
        "short of it, which is what the measure of the document is taken from when the page is read.",
        "A second sentence follows the first to make the paragraph longer still, line after line, all of them filled",
        "out to the same edge, so that the ninetieth percentile of the widths sits at the width of a full line and",
        "the short lines of an address or a title can be told from lines that were cut where the text ran out.",
    ];

    private static StyleText[] ProseAt(double y) => [.. StylePdf.Lines(72, y, 10, 12, "Helvetica", Prose)];

    // The page's structure as one string: tags kept, spans and white space dropped, so "<ul><li>A<ul><li>B</li></ul></li></ul>" can be compared whole.
    private static string Shape(string html)
    {
        string main = html[(html.IndexOf("<main", StringComparison.Ordinal))..];
        main = Regex.Replace(main, "</?span[^>]*>|</?strong>|</?em>", string.Empty);
        main = Regex.Replace(main, @"<(ul|ol|li|p|h[1-6]|figure|figcaption)[^>]*>", "<$1>");
        return Regex.Replace(main, @"\s+", " ").Replace("> <", "><", StringComparison.Ordinal);
    }

    private static string Paragraphs(string html) => string.Join("|", Regex.Matches(html, "<p[ >].*?</p>", RegexOptions.Singleline).Select(static m => Regex.Replace(m.Value, "<[^>]+>", string.Empty)));

    [Fact]
    public void LargeBulletsAndTheSmallOnesUnderThemAreOneListWithSubLists()
    {
        var t = new List<StyleText>(ProseAt(740));
        string[] heads = ["Data sharing is mature", "Code is the weak link", "Preprints are climbing fast"];
        string[] subs = ["Thanks to data management policies", "Only a share of the code is shared", "Up from a small start years ago"];
        for (int i = 0; i < 3; i++)
        {
            double y = 560 - (i * 60);
            t.Add(new StyleText(300, y, 10, "Helvetica-Bold", "\u00B7 " + heads[i]));
            t.Add(new StyleText(330, y - 26, 10, "Helvetica", "\u00B7 " + subs[i]));
        }

        string shape = Shape(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.Contains("<ul><li>Data sharing is mature<ul><li>Thanks to data management policies</li></ul></li><li>Code is the weak link<ul><li>Only a share of the code is shared</li></ul></li><li>Preprints are climbing fast<ul><li>Up from a small start years ago</li></ul></li></ul>", shape, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWrappedEndOfAnItemInABlockOfItsOwnJoinsTheItem()
    {
        var t = new List<StyleText>(ProseAt(740))
        {
            new(300, 560, 10, "Helvetica-Bold", "\u00B7 Preprints are climbing fast"),
            new(330, 534, 10, "Helvetica", "\u00B7 From 13% in 2018 to nearly 50% in"),
            new(330, 524, 10, "Helvetica", "2024"),
            new(300, 490, 10, "Helvetica-Bold", "\u00B7 Protocols and registration lag"),
        };
        string shape = Shape(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.Contains("<li>From 13% in 2018 to nearly 50% in 2024</li>", shape, StringComparison.Ordinal);
        Assert.Contains("<li>Protocols and registration lag</li></ul>", shape, StringComparison.Ordinal);
    }

    [Fact]
    public void AChartTitleBesideTheFirstBulletIsATitleAndAListNotHiddenScraps()
    {
        var t = new List<StyleText>(ProseAt(300))
        {
            new(72, 700, 10, "Helvetica", "Adoption of open science indicators (%)"),
            new(330, 700, 10, "Helvetica-Bold", "\u00B7 Data sharing is mature"),
            new(330, 640, 10, "Helvetica-Bold", "\u00B7 Code is the weak link"),
        };
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.DoesNotContain("aria-hidden", html, StringComparison.Ordinal);
        Assert.Contains("Adoption of open science indicators (%)", Paragraphs(html), StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(html, "<li[ >]"));
    }

    [Fact]
    public void ArrowsThatOpenSeveralLinesAtOneMarginAreBulletsButASingleArrowIsText()
    {
        var t = new List<StyleText>(ProseAt(700));
        string[] items = ["Whether we observe hype depends on theory", "The definition is powerful for activism", "As a research definition it is too narrow"];
        for (int i = 0; i < items.Length; i++)
        {
            t.Add(new StyleText(72, 500 - (i * 30), 10, "Helvetica", "\u2192 " + items[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(3, Regex.Count(html, "<li[ >]"));
        Assert.DoesNotContain("\u2192", Regex.Replace(html, "<[^>]+>", string.Empty), StringComparison.Ordinal);

        var one = new List<StyleText>(ProseAt(700)) { new(72, 500, 10, "Helvetica", "\u2192 a single arrow is a symbol in a sentence") };
        string single = Convert(StylePdf.Build([new StylePage([.. one])]));
        Assert.DoesNotContain("<li", single, StringComparison.Ordinal);
    }

    [Fact]
    public void ACentredListOfAuthorsBrokenAtACommaIsOneParagraphButTitleLinesStayApart()
    {
        var t = new List<StyleText>(ProseAt(300))
        {
            new(93, 700, 11, "Times-Roman", "Jill A. Dechant, Marriah L. Sondreal, Douglas H. Johnson, Lawrence D. Igl,"),
            new(128, 687, 11, "Times-Roman", "Christopher M. Goldade, Paul A. Rabie, and Betty R. Euliss"),
            new(150, 640, 11, "Times-Roman", "What makes exaggeration inappropriate?"),
            new(180, 624, 11, "Times-Roman", "How to respond to hype?"),
        };
        string p = Paragraphs(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.Contains("Lawrence D. Igl, Christopher M. Goldade, Paul A. Rabie, and Betty R. Euliss", p, StringComparison.Ordinal);
        Assert.Contains("What makes exaggeration inappropriate?|How to respond to hype?", p, StringComparison.Ordinal);
    }

    [Fact]
    public void ALabelWhoseColonIsDrawnInTheValuesBoldFontIsAFieldNotAHeading()
    {
        var t = new List<StyleText>(ProseAt(300))
        {
            new(72, 700, 11, "Helvetica", "Licence"),
            new(110, 700, 11, "Helvetica-Bold", ": Creative Commons Attribution 4.0 International (CC BY 4.0)"),
        };
        Assert.DoesNotMatch("<h[1-6][ >]", Convert(StylePdf.Build([new StylePage([.. t])])));
    }

    [Fact]
    public void PiecesOfALineOnASlantThatOverlapSidewaysAreHiddenScrapsNotParagraphs()
    {
        var t = new List<StyleText>(ProseAt(600))
        {
            new(46, 720, 12, "Helvetica", "Guides and"),
            new(76, 724, 12, "Helvetica", "Educational Toolkits"),
            new(149, 729, 12, "Helvetica", "Technical Assistance"),
        };
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Contains("aria-hidden", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ACaptionInAColumnBesideTheTextReadAcrossStaysWithItsPicture()
    {
        var t = new List<StyleText>();
        string[] left = ["Over the past forty years, measurements from a", "global network of stations indicate that only", "about half of the carbon that has been released", "into the atmosphere by fossil fuel burning has", "remained there. The rest has apparently been", "absorbed by the oceans and by land-based"];
        string[] right = ["Figure 1: Top: Atmospheric concentrations", "measured at the observatory since 1958.", "Bottom: Atmospheric carbon increases from", "fossil fuel combustion (red) are compared", "to the measured atmospheric carbon", "buildup (blue) over the same period."];
        for (int i = 0; i < 6; i++)
        {
            t.Add(new StyleText(72, 400 - (i * 12), 10, "Helvetica", left[i]));
            t.Add(new StyleText(330, 400 - (i * 12), 10, "Helvetica", right[i]));
        }

        t.AddRange(ProseAt(740));
        string html = Convert(StylePdf.Build([new StylePage([.. t], [new StyleImage(330, 420, 200, 150)])]));
        string shape = Shape(html);
        Assert.Matches("<figure>.*<figcaption>Figure 1: Top: Atmospheric concentrations measured at the observatory since 1958\\. Bottom: Atmospheric carbon increases from fossil fuel combustion \\(red\\) are compared to the measured atmospheric carbon buildup \\(blue\\) over the same period\\.</figcaption>", shape);
        Assert.Contains("Over the past forty years, measurements from a global network of stations indicate that only about half of the carbon that has been released into the atmosphere by fossil fuel burning has remained there. The rest has apparently been absorbed by the oceans and by land-based", shape, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureRepeatedOnMostPagesIsADecorationAndOneOnlyOnceIsAFigure()
    {
        var pages = new List<StylePage>();
        for (int p = 0; p < 4; p++)
        {
            var images = new List<StyleImage> { new(72, 700, 40, 40) };
            if (p == 0)
            {
                images.Add(new StyleImage(300, 400, 120, 90, Other: true));
            }

            pages.Add(new StylePage([.. ProseAt(660)], [.. images]));
        }

        string html = Convert(StylePdf.Build([.. pages]));
        // Four copies of the letterhead picture are hidden from readers; the picture that appears once stays a figure.
        Assert.Equal(4, Regex.Count(html, "aria-hidden"));
        Assert.Equal(5, Regex.Count(html, "<figure")); // the four hidden copies and the picture that stays a figure
    }

    [Fact]
    public void ACaptionSetWiderThanItsSmallPictureStaysWithThePicture()
    {
        var t = new List<StyleText>();
        string[] left = ["Over the past forty years, measurements from a", "global network of stations indicate that only", "about half of the carbon that has been released", "into the atmosphere by fossil fuel burning has", "remained there. The rest has apparently been", "absorbed by the oceans and by land-based"];
        string[] right = ["Figure 1: Top: Atmospheric concentrations", "measured at the observatory since 1958.", "Bottom: Atmospheric carbon increases from", "fossil fuel combustion (red) are compared", "to the measured atmospheric carbon", "buildup (blue) over the same period."];
        for (int i = 0; i < 6; i++)
        {
            t.Add(new StyleText(72, 400 - (i * 12), 10, "Helvetica", left[i]));
            t.Add(new StyleText(330, 400 - (i * 12), 10, "Helvetica", right[i]));
        }

        t.AddRange(ProseAt(740));
        // The picture is 80 wide; the caption under it runs about 200 wide.
        string html = Convert(StylePdf.Build([new StylePage([.. t], [new StyleImage(330, 420, 80, 60)])]));
        Assert.Matches("<figure>.*<figcaption>Figure 1: Top: Atmospheric concentrations", Shape(html));
    }

    [Fact]
    public void AParagraphCutByAPageBreakGoesOnPastTheLetterheadPictureOfTheNextPage()
    {
        string html = LetterheadDocument(true);
        Assert.Contains("aria-hidden", html, StringComparison.Ordinal);
        string[] paragraphs = Paragraphs(html).Split('|');
        Assert.Single(paragraphs, static p => p.Contains("A paragraph of plain running text", StringComparison.Ordinal));
        Assert.Contains(paragraphs, static p => p.Contains("A paragraph of plain running text", StringComparison.Ordinal) && p.Contains("short of it, which is what the measure", StringComparison.Ordinal));
    }

    [Fact]
    public void AParagraphCutByAPageBreakGoesOnWithoutAPictureToo()
    {
        string[] paragraphs = Paragraphs(LetterheadDocument(false)).Split('|');
        Assert.Contains(paragraphs, static p => p.Contains("A paragraph of plain running text", StringComparison.Ordinal) && p.Contains("short of it, which is what the measure", StringComparison.Ordinal));
    }

    [Fact]
    public void NumberedItemsSetInBlocksOfTheirOwnAreStillNumberedItemsWhenTheNeighbourStandsAtTheSameMargin()
    {
        // Items 1 to 4 are separated by displays, so each is a block of its own; items 2 and 4 would be paragraphs if only a list of several items counted.
        var t = new List<StyleText>(ProseAt(740));
        string[] items = ["Let the sets A and B be finite, with n elements and m elements.", "For any sets A and B the inclusion gives the bound.", "The identity mapping of any set A is a bijection onto A.", "The composition of two such functions is again one."];
        for (int i = 0; i < items.Length; i++)
        {
            t.Add(new StyleText(72, 560 - (i * 70), 10, "Helvetica", (i + 1) + ". " + items[i]));
            t.Add(new StyleText(200, 540 - (i * 70), 10, "Helvetica", "x = y + z"));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(4, Regex.Count(html, "<li[ >]"));
        Assert.DoesNotContain("2. For any sets", Paragraphs(html), StringComparison.Ordinal);
        Assert.DoesNotContain("4. The composition", Paragraphs(html), StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberedParagraphWithNoNeighbourInTheSameMarginStaysAParagraph()
    {
        var t = new List<StyleText>(ProseAt(740))
        {
            new(72, 560, 10, "Helvetica", "3. This paragraph begins with a number and stands alone on the page."),
        };
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(0, Regex.Count(html, "<li[ >]"));
        Assert.Contains("3. This paragraph begins with a number", Paragraphs(html), StringComparison.Ordinal);
    }

    private static string LetterheadDocument(bool picture)
    {
        var pages = new List<StylePage>();
        for (int p = 0; p < 3; p++)
        {
            // Every page opens with the same picture; page 2 goes on in the middle of the sentence page 1 stopped in.
            StyleText[] text = p switch
            {
                0 => [.. StylePdf.Lines(72, 660, 10, 12, "Helvetica", Prose[0], Prose[1], Prose[2], Prose[3])],
                1 => [.. StylePdf.Lines(72, 660, 10, 12, "Helvetica", Prose[4], Prose[5], Prose[6], Prose[7])],
                _ => [.. StylePdf.Lines(72, 660, 10, 12, "Helvetica", "Closing words of the document, on a page of their own.")],
            };
            pages.Add(new StylePage(text, picture ? [new StyleImage(72, 700, 40, 40)] : null));
        }

        return Convert(StylePdf.Build([.. pages]));
    }
}

