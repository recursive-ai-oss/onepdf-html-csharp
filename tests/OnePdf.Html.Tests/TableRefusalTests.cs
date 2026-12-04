using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// What the table finder refuses to call a table (a drawing's grid lines, line numbers down a margin, the boxes of a form), what it keeps in one row
/// (cells that wrap or are centred, note marks over numbers), and the joins across a page break past a note. Each page is a small generated file.
/// </summary>
public class TableRefusalTests
{
    private static string Convert(string name) => PdfHtml.Convert(File.ReadAllBytes(TestData.Of("eval", "refusals", name)), new PdfHtmlOptions());

    private static int Count(string html, string pattern) => Regex.Count(html, pattern);

    [Fact]
    public void GridLinesOfADrawingAreNotATable()
    {
        // The same ruled grid is a table when nothing is drawn across it and not when a route is.
        string control = Convert("art-grid-control.pdf");
        Assert.Equal(1, Count(control, "<table[ >]"));
        Assert.Equal(6, Count(control, "<tr[ >]"));
        string art = Convert("art-grid.pdf");
        Assert.DoesNotContain("<table", art, StringComparison.Ordinal);
        Assert.Contains("Aldbury", art, StringComparison.Ordinal);
    }

    [Fact]
    public void LineNumbersDownTheMarginAreNotATableColumn()
    {
        string html = Convert("pleading-numbers.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("JOHN SARABIA, individually", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBoxesOfAFormAreNotATable()
    {
        string html = Convert("form-grid.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        // The labels are still read, in the order of the page, and each box is its own item rather than a line that runs on into the next box.
        int a = html.IndexOf("Name of the vessel owner", StringComparison.Ordinal);
        int b = html.IndexOf("Date of arrival at the pier", StringComparison.Ordinal);
        int c = html.IndexOf("Signature of the owner", StringComparison.Ordinal);
        Assert.True(a >= 0 && a < b && b < c);
        Assert.DoesNotContain("owner 2.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("pier 6.", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CellsThatWrapOverSeveralLinesStayInTheirRow()
    {
        string html = Convert("wrapped-cells.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(5, Count(html, "<tr[ >]"));
        Assert.Equal(15, Count(html, "<t[hd][ >]"));
        Assert.Contains("sold by the metre, for moorings", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ALineSetAboveTheMiddleOfARowIsNotARowOfItsOwn()
    {
        string html = Convert("centred-rows.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(5, Count(html, "<tr[ >]"));
        Assert.Equal(20, Count(html, "<t[hd][ >]"));
        Assert.Matches("Mean wind[^<]*(<[^>]+>)*[^<]*speed", html);
    }

    [Fact]
    public void RaisedNoteMarksJoinTheRowOfTheirNumber()
    {
        string html = Convert("note-marks.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(7, Count(html, "<tr[ >]"));
        Assert.Equal(28, Count(html, "<t[hd][ >]"));
        // The mark is written with its number, not as a cell or a row of its own.
        Assert.Matches(@"1000\.5(</span>)?(<span[^>]*>)?<sup>a</sup>|1000\.5[^<]*(<[^>]+>)*a<", html);
    }

    [Fact]
    public void ATableCutByAPageBreakIsOneTableWhenANoteStandsUnderItsFirstPart()
    {
        string html = Convert("table-note-break.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(33, Count(html, "<tr[ >]"));
        // The note keeps its place after the table, once.
        Assert.Equal(1, Count(html, "figures for the last quarter are provisional"));
        Assert.True(html.IndexOf("provisional", StringComparison.Ordinal) > html.LastIndexOf("</table>", StringComparison.Ordinal));
    }

    [Fact]
    public void AParagraphCutByAPageBreakIsOneParagraphWhenAFootnoteStandsUnderItsFirstPart()
    {
        string html = Convert("paragraph-note-break.pdf");
        Assert.Equal(1, Count(html, "closed the meeting"));
        Match p = Regex.Match(html, "<p>(?:(?!</p>).)*pontoon on the north side(?:(?!</p>).)*</p>", RegexOptions.Singleline);
        Assert.True(p.Success);
        Assert.Contains("gales, and that the contractor", p.Value, StringComparison.Ordinal);
        Assert.Contains("The county grant was approved", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ATableWhoseCaptionIsReadAfterItsFirstPartStillJoinsItsSecondPart()
    {
        // The caption's two halves are far apart on the line, so the text layer reads the table between them.
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(TestData.Of("eval", "files", "report-01-gov000331.pdf")), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        string html = PdfHtml.Convert(ms.ToArray(), new PdfHtmlOptions());
        // The table of the watches and warnings (Table 5) is the one whose header names the action and the location.
        Match t = Regex.Match(html, "<table(?:(?!</table>).)*>Action<(?:(?!</table>).)*Location<(?:(?!</table>).)*</table>", RegexOptions.Singleline);
        Assert.True(t.Success);
        Assert.Equal(29, Count(t.Value, "<tr[ >]"));
        // Its caption is read before the table, though the text layer reads the table between the caption's halves.
        Assert.True(html.IndexOf("Table 5. Watch and warning summary", StringComparison.Ordinal) is var c and >= 0 && c < t.Index);
    }

    private static string ConvertWithoutTags(string file)
    {
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(TestData.Of("eval", "files", file)), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        return PdfHtml.Convert(ms.ToArray(), new PdfHtmlOptions());
    }

    [Fact]
    public void BoxesSideBySideOnASlideAreNotATable()
    {
        // Four filled boxes whose centred lines share baselines: cards, not rows and columns.
        string html = Convert("cards.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("Boat owners", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberedHeadingOverATableIsNotItsFirstRow()
    {
        string html = Convert("numbered-heading-table.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(5, Count(html, "<tr[ >]"));
        Assert.Matches("<h[1-6]|<p[ >]", html);
        Match t = Regex.Match(html, "<table.*</table>", RegexOptions.Singleline);
        Assert.DoesNotContain("Thirty day simulation", t.Value, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Thirty day simulation", StringComparison.Ordinal) < t.Index);
    }

    [Fact]
    public void AHeaderCellThatWrapsAgainstTheBottomOfItsRowIsOneCell()
    {
        string html = Convert("wrapped-header-cells.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        // The header and five rows: the lines that wrap at a tighter leading and the four-line last cell add no rows of their own.
        Assert.Equal(6, Count(html, "<tr[ >]"));
        Assert.Matches("<th[^>]*>(<[^>]+>)*Cover age(<[^>]+>)*</th>", html);
        Assert.Matches("<td[^>]*>(<[^>]+>)*Software \\(with the full report of the stage\\)(<[^>]+>)*</td>", html);
        Assert.Contains("Tank agitator for the tank", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ADoubledRuleBoundsNoRow()
    {
        string html = Convert("double-rule.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(4, Count(html, "<tr[ >]"));
    }

    [Fact]
    public void TheSquaresOfANumberToFillInAreNotATable()
    {
        // The boxes for the social security number on a tax form, drawn as a grid with a label beside them, are empty: nothing there is a table.
        string html = ConvertWithoutTags("page-tree-w9-damaged.pdf");
        Assert.DoesNotContain("Social security number</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Social security number</th>", html, StringComparison.Ordinal);
        Assert.Contains("Social security number", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WrappedKoreanAndLatinCellsOnOneBaselineMakeOneRow()
    {
        // Korean text and Latin letters or digits of one size sit in boxes of different heights, so their rows used to fall apart into several rows.
        string html = ConvertWithoutTags("cjk-09-zen19615417.pdf");
        Assert.Equal(5, Count(html, "<table[ >]"));
        var rows = Regex.Matches(html, "<table(?:(?!</table>).)*</table>", RegexOptions.Singleline).Select(static m => Count(m.Value, "<tr[ >]")).ToList();
        Assert.Equal([6, 3, 6, 6, 5], rows);
        Assert.Matches("<th[^>]*>(<[^>]+>)*커버리 지(<[^>]+>)*</th>", html);
    }

    [Fact]
    public void ADotLeaderContentsListIsNotATable()
    {
        string html = Convert("contents-leaders.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("Method and materials", html, StringComparison.Ordinal);
    }

    [Fact]
    public void NumberedDefinitionsAreNotATable()
    {
        string html = Convert("outline-definitions.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("The person in command of a vessel.", html, StringComparison.Ordinal);
    }

    [Fact]
    public void DottedRowNumbersBesideFiguresStillMakeATable()
    {
        // The control for the two rules above: the first column counts 1.1, 1.2, 1.3, 2.1, but the other columns are figures.
        string html = Convert("outline-ids-control.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(6, Count(html, "<tr[ >]"));
    }

    [Fact]
    public void TheClosingBracketsOfACourtCaptionAreNotATableColumn()
    {
        string html = Convert("pleading-caption.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("Pier Holdings, Ltd.,", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStripOverAJournalsFirstPageIsNotATable()
    {
        string html = Convert("header-strip.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("JOURNAL OF HARBOUR STUDIES", html, StringComparison.Ordinal);
        Assert.Contains("Published 1 August", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKeyOfAChartIsNotATable()
    {
        string html = Convert("chart-legend.pdf");
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains("Growth", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("equation-array.pdf", "The estimates are given")]
    [InlineData("box-diagram.pdf", "Block diagram of the normaliser")]
    [InlineData("poem.pdf", "Autumn Song")]
    [InlineData("sparse-frame.pdf", "More running text follows the figure")]
    public void EquationsDiagramsAndVerseAreNotTables(string name, string text)
    {
        string html = Convert(name);
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
        Assert.Contains(text, html, StringComparison.Ordinal);
    }

    [Fact]
    public void ALabelColumnBesideTheFirstOneSpansTheRowsOfItsGroup()
    {
        // The class is named once, in the second column, over the three rows of its group.
        string html = Convert("rowspan-second-column.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(7, Count(html, "<tr[ >]"));
        Assert.Equal(2, Count(html, "rowspan=\"3\""));
        Assert.Matches("rowspan=\"3\"[^>]*>(<[^>]+>)*Mammals", html);
    }

    [Fact]
    public void HeaderCellsThatWrapOverSeveralLinesAreOneHeaderRow()
    {
        // "1993-1994 / U.S. Market Share / (percent)" and "Percent / Change" are two header cells, not three header rows with empty cells.
        string html = Convert("wrapped-header-lines.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Match head = Regex.Match(html, "<thead.*?</thead>", RegexOptions.Singleline);
        Assert.True(head.Success);
        Assert.Equal(1, Count(head.Value, "<tr[ >]"));
        Assert.Equal(5, Count(head.Value, "<th[ >]"));
        Assert.Contains("U.S. Market Share", head.Value, StringComparison.Ordinal);
        Assert.Contains("Percent Change", Regex.Replace(head.Value, "<[^>]+>", ""), StringComparison.Ordinal);
    }
}
