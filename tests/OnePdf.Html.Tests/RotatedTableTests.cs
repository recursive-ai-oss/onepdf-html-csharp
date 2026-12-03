using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Tables whose text runs sideways on the displayed page (a page turned by /Rotate, a table drawn turned on an upright page) are found as the table a reader sees.</summary>
public class RotatedTableTests
{
    private static string Held(string name) => TestData.Of("eval", "heldout", name);

    private static string ConvertUntagged(string path, PdfHtmlOptions? options = null)
    {
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(path), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        return PdfHtml.Convert(ms.ToArray(), options ?? new PdfHtmlOptions());
    }

    private static int Count(string html, string pattern) => Regex.Count(html, pattern);

    public static TheoryData<string, int, int> Tables
    {
        get
        {
            var data = new TheoryData<string, int, int>();
            (string Name, int Rows, int Cells)[] bases =
            [
                ("unruled", 7, 28), ("headrule", 8, 32), ("zebra", 9, 36), ("ruled", 7, 28), ("wrapped-unruled", 5, 15), ("rowspans-unruled", 6, 21), ("multihead-unruled", 6, 27),
            ];
            foreach ((string name, int rows, int cells) in bases)
            {
                foreach (string kind in new[] { "rot90", "rot180", "rot270", "side90", "side270" })
                {
                    data.Add($"h-{kind}-{name}.pdf", rows, cells);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void TurnedTableHasTheRowsAndCellsOfTheUprightOne(string name, int rows, int cells)
    {
        string html = ConvertUntagged(Held(name));
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(rows, Count(html, "<tr[ >]"));
        Assert.Equal(cells, Count(html, "<t[hd][ >]"));
        Assert.Contains("<th", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("h-rot90-unruled.pdf")]
    [InlineData("h-rot270-unruled.pdf")]
    [InlineData("h-side90-headrule.pdf")]
    public void RowsReadInTheOrderTheReaderSeesThem(string name)
    {
        string html = ConvertUntagged(Held(name));
        int town = html.IndexOf(">Town<", StringComparison.Ordinal);
        int aldbury = html.IndexOf(">Aldbury<", StringComparison.Ordinal);
        int bexley = html.IndexOf(">Bexley<", StringComparison.Ordinal);
        Assert.InRange(town, 0, aldbury - 1);
        Assert.InRange(aldbury, 0, bexley - 1);

        // The header names the columns: the first row's cells are the header's.
        Assert.Matches("<thead><tr><th[^>]*><span[^>]*>Town</span></th><th[^>]*><span[^>]*>Visits</span></th>", html);
    }

    [Theory]
    [InlineData("h-rot90-unruled.pdf")]
    [InlineData("h-side270-unruled.pdf")]
    public void SidewaysTextIsNotHiddenAsDecoration(string name)
    {
        string html = ConvertUntagged(Held(name));
        Assert.DoesNotContain("class=\"decoration\"", html, StringComparison.Ordinal);
        Assert.Contains("Visits by town", html, StringComparison.Ordinal);
        Assert.Contains("The table below was compiled", html, StringComparison.Ordinal);
    }

    [Fact]
    public void UprightTableOfTurnedPageIsUnchangedByTheFrame()
    {
        // The same table upright and drawn turned give the same table.
        string upright = ConvertUntagged(TestData.Of("eval", "semantic", "t-unruled.pdf"));
        string turned = ConvertUntagged(Held("h-rot90-unruled.pdf"));
        Assert.Equal(Count(upright, "<t[hd][ >]"), Count(turned, "<t[hd][ >]"));
        Assert.Equal(Count(upright, "<tr[ >]"), Count(turned, "<tr[ >]"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FrameMapsPointsAndBoxesBackAndForth(int turn)
    {
        var frame = new TableFrame(turn, 600, 800);
        (double x, double y) = frame.Map(120, 340);
        (double bx, double by) = frame.Unmap(x, y);
        Assert.Equal(120, bx, 9);
        Assert.Equal(340, by, 9);
        var box = new PdfRectangle(10, 20, 110, 70);
        PdfRectangle round = frame.Unmap(frame.Map(box));
        Assert.Equal(box.Left, round.Left, 9);
        Assert.Equal(box.Bottom, round.Bottom, 9);
        Assert.Equal(box.Right, round.Right, 9);
        Assert.Equal(box.Top, round.Top, 9);

        // The frame keeps the page inside [0, Width] x [0, Height].
        PdfRectangle page = frame.Map(new PdfRectangle(0, 0, 600, 800));
        Assert.Equal(0, page.Left, 9);
        Assert.Equal(0, page.Bottom, 9);
        Assert.Equal(frame.Width, page.Right, 9);
        Assert.Equal(frame.Height, page.Top, 9);
    }

    [Fact]
    public void TextRunningDownwardReadsLeftToRightInTheFrame()
    {
        // Text that runs downward (turn 1): its start is at the top of the page, its end at the bottom.
        var frame = new TableFrame(1, 600, 800);
        (double startX, _) = frame.Map(300, 700);
        (double endX, _) = frame.Map(300, 100);
        Assert.True(startX < endX);

        // The next line of such text stands to the left of the one before, and is the next line down in the frame.
        (_, double firstY) = frame.Map(300, 700);
        (_, double nextY) = frame.Map(280, 700);
        Assert.True(nextY < firstY);
    }

    [Fact]
    public void ConvertingTurnedPagesTwiceGivesTheSameBytes()
    {
        string once = ConvertUntagged(Held("h-rot270-rowspans-unruled.pdf"), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string again = ConvertUntagged(Held("h-rot270-rowspans-unruled.pdf"), new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        Assert.Equal(once, again);
    }
}
