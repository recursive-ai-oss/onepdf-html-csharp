using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// A table that a page break leaves with one single row on the next page: that row has no table of its own to be recognised in, so it is joined to the
/// table above it when its cells stand under the columns of that table.
/// </summary>
public class TableContinuationRowTests
{
    private static readonly double[] ColumnX = [72, 250, 340, 430];

    private static IEnumerable<StyleText> Row(double y, string font, params string[] cells)
    {
        for (int c = 0; c < cells.Length; c++)
        {
            // Figures line up on their left edge in this layout, as the columns of an unruled table usually do.
            yield return new StyleText(ColumnX[c], y, 10, font, cells[c]);
        }
    }

    private static StyleText[] FirstPage(int rows, bool header = true)
    {
        var t = new List<StyleText>();
        string[] names = ["Ashford", "Brenton", "Calder", "Dalton", "Elmwood", "Farnley", "Grafton", "Hadley", "Irwell", "Jarrow", "Kendal", "Linton"];
        double y = 120 + (rows * 15);
        if (header)
        {
            t.AddRange(Row(y + 15, "Helvetica-Bold", "Region", "Sales", "Orders", "Returns"));
        }

        for (int i = 0; i < rows; i++)
        {
            t.AddRange(Row(y - (i * 15), "Helvetica", names[i % names.Length], (1200 + (i * 37)).ToString(System.Globalization.CultureInfo.InvariantCulture), (80 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), (3 + i).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return [.. t];
    }

    private static string Convert(params StylePage[] pages) => PdfHtml.Convert(StylePdf.Build(pages), new PdfHtmlOptions());

    private static int Count(string html, string pattern) => Regex.Count(html, pattern);

    [Fact]
    public void ALoneRowAtTheTopOfThePageJoinsTheTableAboveIt()
    {
        string html = Convert(
            new StylePage(FirstPage(8)),
            new StylePage([.. Row(740, "Helvetica", "Mablethorpe", "4410", "112", "9")]));
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(10, Count(html, "<tr[ >]"));
        Assert.Contains("Mablethorpe", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<p[^>]*>(?:<[^>]+>)*Mablethorpe", html);
    }

    [Fact]
    public void ALoneRowOnEachOfTwoFollowingPagesJoinsToo()
    {
        string html = Convert(
            new StylePage(FirstPage(8)),
            new StylePage([.. Row(740, "Helvetica", "Mablethorpe", "4410", "112", "9")]),
            new StylePage([.. Row(740, "Helvetica", "Norwich", "2290", "75", "4")]));
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(11, Count(html, "<tr[ >]"));
    }

    [Fact]
    public void ALoneLineOfProseUnderATableIsNotMadeARow()
    {
        string html = Convert(
            new StylePage(FirstPage(8)),
            new StylePage([new StyleText(72, 740, 10, "Helvetica", "The figures above are preliminary and will be revised once the audit is complete.")]));
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(9, Count(html, "<tr[ >]"));
        Assert.Matches("<p[^>]*>(?:<[^>]+>)*The figures above", html);
    }

    [Fact]
    public void ALoneRowThatDoesNotStandUnderTheColumnsIsNotMadeARow()
    {
        string html = Convert(
            new StylePage(FirstPage(8)),
            new StylePage([new StyleText(120, 740, 10, "Helvetica", "Mablethorpe"), new StyleText(300, 740, 10, "Helvetica", "4410"), new StyleText(380, 740, 10, "Helvetica", "112"), new StyleText(500, 740, 10, "Helvetica", "9")]));
        Assert.Equal(9, Count(html, "<tr[ >]"));
    }

    [Fact]
    public void ARowIsNotMadeWhenTheTableAboveDoesNotEndThePage()
    {
        // The table stands in the middle of its page, with text under it: nothing of it goes on.
        var first = new List<StyleText>(FirstPage(8)) { new(72, 60, 10, "Helvetica", "A closing remark that follows the table on the same page.") };
        string html = Convert(new StylePage([.. first.Select(static t => t with { Y = t.Y + 400 })]), new StylePage([.. Row(740, "Helvetica", "Mablethorpe", "4410", "112", "9")]));
        Assert.Equal(9, Count(html, "<tr[ >]"));
    }

    private static PdfHtmlTable Previous(bool ruled)
    {
        var cells = new List<PdfHtmlTableCell>();
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                cells.Add(new PdfHtmlTableCell(r, c, 1, 1, new PdfRectangle(c * 100, 0, (c * 100) + 100, 10), r == 0, "x" + r + c, []));
            }
        }

        return new PdfHtmlTable(new PdfRectangle(0, 0, 300, 700), 3, 3, cells, 1, 0, ruled, false, [(0, 100), (100, 200), (200, 300)], false, true);
    }

    private static PdfHtmlTextWord Word(string text, double left, double right) => new(text, new PdfRectangle(left, 700, right, 710), 10);

    [Fact]
    public void ARowOfARuledTableTakesTheBoxesOfTheGridWhateverTheTextDoesInThem()
    {
        // Centred text in wide boxes matches no edge of the boxes; the grid's own columns are what the row belongs to.
        PdfHtmlTextWord[] words = [Word("alpha", 30, 70), Word("beta", 130, 170), Word("gamma", 230, 270)];
        Assert.NotNull(PdfHtmlTables.LoneRow(Previous(ruled: true), words, atPageBottom: true));
    }

    [Fact]
    public void ARowOfAnUnruledTableMustLineUpWithAColumnEdge()
    {
        // Edges and centres of these cells are all more than a few points from the column's own.
        PdfHtmlTextWord[] words = [Word("alpha", 10, 50), Word("beta", 110, 150), Word("gamma", 210, 250)];
        Assert.Null(PdfHtmlTables.LoneRow(Previous(ruled: false), words, atPageBottom: true));
        PdfHtmlTextWord[] aligned = [Word("alpha", 1, 41), Word("beta", 101, 141), Word("gamma", 201, 241)];
        Assert.NotNull(PdfHtmlTables.LoneRow(Previous(ruled: false), aligned, atPageBottom: true));
    }

    [Fact]
    public void ALineWithOneFilledColumnOrWordsOverAGapIsNotARow()
    {
        Assert.Null(PdfHtmlTables.LoneRow(Previous(ruled: true), [Word("alpha", 30, 70), Word("beta", 80, 90)], atPageBottom: true));
        Assert.Null(PdfHtmlTables.LoneRow(Previous(ruled: true), [Word("alpha", 30, 70), Word("beta", 130, 170), Word("gamma", 400, 440)], atPageBottom: true));
    }
}
