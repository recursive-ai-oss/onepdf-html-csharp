using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Rules for text read from layout alone that need a whole page of evidence: stacks of lines, cover titles, running heads, lists over columns.</summary>
public class UntaggedLayoutRuleTests
{
    private static string Convert(byte[] pdf) => PdfHtml.Convert(pdf, new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    // Full lines of running text, so the document has a body size and a measure (how far a wrapped line reaches).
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

    // Widths of the capitals Helvetica sets (per 1000 em), so a line can be centred on the page's middle.
    private static StyleText Centred(double y, double size, string text)
    {
        const string caps = "ABCDEFGHIJKLMNOPQRSTUVWXYZ :-.";
        int[] widths = [667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 333, 278];
        double w = text.Sum(c => widths[caps.IndexOf(c, StringComparison.Ordinal)]) * size / 1000;
        return new StyleText(306 - (w / 2), y, size, "Helvetica", text);
    }

    private static StyleText[] ProseAt(double y) => [.. StylePdf.Lines(72, y, 10, 12, "Helvetica", Prose)];

    private static string Paragraphs(string html) => string.Join("|", Regex.Matches(html, "<p[ >].*?</p>", RegexOptions.Singleline).Select(static m => Regex.Replace(m.Value, "<[^>]+>", string.Empty)));

    [Fact]
    public void ATitleStackSetFarApartOnACoverIsOneParagraphPerLineNotOneHeading()
    {
        List<StyleText> t = [.. ProseAt(300)];
        t.Add(Centred(700, 22, "EFFECTS OF MANAGEMENT"));
        t.Add(Centred(672, 22, "ON BIRDS:"));
        t.Add(Centred(644, 22, "NELSON SHARP-TAILED SPARROW"));
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.DoesNotMatch("<h[1-6][ >]", html);
        string p = Paragraphs(html);
        Assert.Contains("EFFECTS OF MANAGEMENT|ON BIRDS:|NELSON SHARP-TAILED SPARROW", p, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortCapitalisedLinesWellShortOfTheMeasureAreOneParagraphEach()
    {
        List<StyleText> t = [.. ProseAt(700)];
        t.AddRange(StylePdf.Lines(72, 520, 10, 12, "Helvetica", "Grasslands Ecosystem Initiative", "Northern Prairie Wildlife Center", "Geological Survey", "Jamestown, North Dakota 58401"));
        string p = Paragraphs(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.Contains("Grasslands Ecosystem Initiative|Northern Prairie Wildlife Center|Geological Survey|Jamestown, North Dakota 58401", p, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortLinesThatEachCarryALabelAndAColonStayOneRecord()
    {
        List<StyleText> t = [.. ProseAt(700)];
        t.AddRange(StylePdf.Lines(72, 520, 10, 12, "Helvetica", "Received: 16-01-2026", "Accepted: 27-02-2026", "Published: 19-03-2026"));
        string p = Paragraphs(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.Contains("Received: 16-01-2026 Accepted: 27-02-2026 Published: 19-03-2026", p, StringComparison.Ordinal);
    }

    [Fact]
    public void ABoldLineThatFillsTheColumnAndGoesOnInAPlainLineIsOneParagraphNotAHeadingAndAParagraph()
    {
        List<StyleText> t = [.. ProseAt(500)];
        t.Add(new StyleText(72, 700, 10, "Helvetica-Bold", "The Flowing Water Paradigm sets out a method for keeping ink moving in the heads of a printer and"));
        t.Add(new StyleText(72, 688, 10, "Helvetica", "so avoiding the settling of white pigment"));
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.DoesNotMatch("<h[1-6][ >]", html);
        Assert.Contains("and so avoiding the settling of white pigment", Paragraphs(html), StringComparison.Ordinal);
    }

    [Fact]
    public void ALineThatEndsOnAFunctionWordLeadsIntoWhatFollowsAndIsNoHeading()
    {
        List<StyleText> t = [.. ProseAt(700)];
        t.Add(new StyleText(72, 560, 10, "Helvetica-Bold", "A binary relation on a set A is said to be"));
        t.AddRange(StylePdf.Lines(72, 546, 10, 12, "Helvetica", "reflexive if every element is related to itself."));
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.DoesNotMatch("<h[1-6][ >]", html);
    }

    [Fact]
    public void ARunningHeadKeptInOneTextBlockWithThePageTextIsFurnitureOnEveryPage()
    {
        StyleText[] Page(string tail) =>
        [
            new StyleText(72, 760, 10, "Helvetica", "International Journal of Trends in Emerging Research"),
            .. StylePdf.Lines(72, 748, 10, 12, "Helvetica", [.. Prose.Select(l => l + tail)]),
        ];
        string html = Convert(StylePdf.Build([new StylePage(Page(" a")), new StylePage(Page(" b")), new StylePage(Page(" c"))]));
        Assert.DoesNotContain("<aside", html, StringComparison.Ordinal);
        Assert.Contains("doc-pageheader", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<p[^>]*>(<[^>]+>)*International Journal of Trends in Emerging Research (<[^>]+>)*A paragraph", html);
    }

    [Fact]
    public void ABulletColumnAndItsTextInSeparateBlocksAreOneList()
    {
        List<StyleText> t = [.. ProseAt(700)];
        string[] items = ["Reflexive if every element is related to itself", "Symmetric if the relation holds both ways", "Transitive if it chains through a third"];
        for (int i = 0; i < items.Length; i++)
        {
            t.Add(new StyleText(72, 520 - (i * 14), 10, "Courier", "\u00B7"));
            t.Add(new StyleText(86, 520 - (i * 14), 10, "Helvetica", items[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(1, Regex.Count(html, "<ul[ >]"));
        Assert.Equal(3, Regex.Count(html, "<li[ >]"));
        Assert.DoesNotContain("\u2022", Regex.Replace(html, "<[^>]+>", string.Empty), StringComparison.Ordinal);
    }

    [Fact]
    public void ABulletColumnReadAsATableWithItsTextColumnIsOneList()
    {
        List<StyleText> t = [.. ProseAt(700)];
        string[] items = ["Reflexive if every element is related to itself", "Symmetric if the relation holds both ways", "Transitive if it chains through a third"];
        for (int i = 0; i < items.Length; i++)
        {
            t.Add(new StyleText(72, 520 - (i * 14), 10, "Courier", "\u00B7"));
            t.Add(new StyleText(150, 520 - (i * 14), 10, "Helvetica", items[i]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(1, Regex.Count(html, "<ul[ >]"));
        Assert.Equal(3, Regex.Count(html, "<li[ >]"));
        Assert.DoesNotContain("\u2022", Regex.Replace(html, "<[^>]+>", string.Empty), StringComparison.Ordinal);
    }

    [Fact]
    public void ABulletedListThatRunsOnInTheNextColumnIsOneList()
    {
        string[] left = ["First point of the left column, which is long enough", "to wrap onto a second line here.", "Second point of the left column goes on a", "while until it wraps once.", "Third point of the left column, with a", "second line to finish it."];
        string[] right = ["Fourth point at the top of the right column is", "also long enough to wrap around.", "Fifth point of the right column, again long", "enough to go on to a second line.", "Sixth point of the right column and the", "last one of the list."];
        var t = new List<StyleText>();
        for (int i = 0; i < 3; i++)
        {
            t.Add(new StyleText(60, 700 - (i * 36), 10, "Helvetica", "\u00B7 " + left[2 * i]));
            t.Add(new StyleText(72, 688 - (i * 36), 10, "Helvetica", left[(2 * i) + 1]));
            t.Add(new StyleText(330, 700 - (i * 36), 10, "Helvetica", "\u00B7 " + right[2 * i]));
            t.Add(new StyleText(342, 688 - (i * 36), 10, "Helvetica", right[(2 * i) + 1]));
        }

        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.Equal(6, Regex.Count(html, "<li[ >]"));
        Assert.Equal(1, Regex.Count(html, "<ul[ >]"));
    }

    [Fact]
    public void AWebAddressUnderATitleIsNotTheEndOfTheTitle()
    {
        List<StyleText> t = [.. ProseAt(300)];
        t.Add(Centred(700, 10, "A TITLE WITHOUT A STOP"));
        t.Add(new StyleText(220, 669, 10, "Helvetica", "https://doi.org/10.5281/zenodo.14166681"));
        string p = Paragraphs(Convert(StylePdf.Build([new StylePage([.. t])])));
        Assert.DoesNotContain("STOPhttps", p, StringComparison.Ordinal);
        Assert.DoesNotContain("STOP https", p, StringComparison.Ordinal);
    }

    [Fact]
    public void AChartTitleAndTheFirstBulletOfAListOnOneBaselineAreTwoThings()
    {
        List<StyleText> t = [.. ProseAt(300)];
        t.Add(new StyleText(72, 700, 10, "Helvetica", "Adoption of open science indicators"));
        t.Add(new StyleText(330, 700, 10, "Helvetica", "\u00B7 Data sharing is mature"));
        t.Add(new StyleText(330, 688, 10, "Helvetica", "\u00B7 Code is the weak link"));
        string html = Convert(StylePdf.Build([new StylePage([.. t])]));
        Assert.DoesNotContain("indicators Data", Regex.Replace(html, "<[^>]+>", " ").Replace("  ", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Matches("<li[^>]*>(<[^>]+>)*Data sharing is mature", html);
    }
}
