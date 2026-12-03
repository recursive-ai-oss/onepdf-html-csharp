using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Tables found in untagged pages: one real table per source table, cells and header rows kept, continued tables joined, and no table where the page has none.</summary>
public class TableTests
{
    private static string Eval(string name) => Path.Combine(TestData.Root, "eval", "semantic", name);

    /// <summary>Converts a generated document after removing its tags, so that only detection can produce tables.</summary>
    private static string ConvertUntagged(string name, PdfHtmlOptions? options = null)
    {
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(Eval(name)), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        return PdfHtml.Convert(ms.ToArray(), options ?? new PdfHtmlOptions());
    }

    private static int Count(string html, string pattern) => Regex.Count(html, pattern);

    public static TheoryData<string, int, int> Tables => new()
    {
        { "t-ruled.pdf", 7, 28 },
        { "t-unruled.pdf", 7, 28 },
        { "t-headrule.pdf", 8, 32 },
        { "t-rowrules.pdf", 7, 28 },
        { "t-zebra.pdf", 9, 36 },
        { "t-wrapped-ruled.pdf", 5, 15 },
        { "t-wrapped-unruled.pdf", 5, 15 },
        { "t-beside.pdf", 6, 24 },
        { "t-beside-ruled.pdf", 6, 24 },
        { "t-rowheaders-ruled.pdf", 5, 20 },
        { "t-rowheaders-unruled.pdf", 5, 20 },
    };

    [Theory]
    [MemberData(nameof(Tables))]
    public void DetectedTableHasTheRowsAndCellsOfTheSource(string name, int rows, int cells)
    {
        string html = ConvertUntagged(name);
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(rows, Count(html, "<tr[ >]"));
        Assert.Equal(cells, Count(html, "<t[hd][ >]"));
        Assert.Contains("<th", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("t-rowspans-ruled.pdf")]
    [InlineData("t-rowspans-unruled.pdf")]
    public void RowSpansAreWrittenAsSpans(string name)
    {
        string html = ConvertUntagged(name);
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Matches("rowspan=\"[2-9]\"", html);
    }

    [Theory]
    [InlineData("t-colspans-ruled.pdf")]
    [InlineData("t-multihead-ruled.pdf")]
    [InlineData("t-multihead-unruled.pdf")]
    [InlineData("t-multihead-headrule.pdf")]
    public void ColumnSpansAndTwoHeaderRowsAreKept(string name)
    {
        string html = ConvertUntagged(name);
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Matches("colspan=\"[2-9]\"", html);
    }

    [Theory]
    [InlineData("t-cont-ruled.pdf")]
    [InlineData("t-cont-unruled.pdf")]
    [InlineData("t-cont-headrule.pdf")]
    [InlineData("t-cont-norepeat-ruled.pdf")]
    [InlineData("t-cont-norepeat-unruled.pdf")]
    public void TableContinuedOverPagesIsOneTableWithOneHeader(string name)
    {
        string html = ConvertUntagged(name);
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(81, Count(html, "<tr[ >]"));
        Assert.Equal(324, Count(html, "<t[hd][ >]"));
        Assert.Equal(4, Count(html, "<th[ >]"));
    }

    [Theory]
    [InlineData("n-keyvalue.pdf")]
    [InlineData("n-keyvalue-plain.pdf")]
    [InlineData("n-toc.pdf")]
    [InlineData("article.pdf")]
    [InlineData("lists.pdf")]
    [InlineData("columns.pdf")]
    public void PagesWithoutATableGetNone(string name)
    {
        Assert.DoesNotContain("<table", ConvertUntagged(name), StringComparison.Ordinal);
    }

    [Fact]
    public void SerialAndParallelOutputAreByteIdentical()
    {
        string serial = ConvertUntagged("t-cont-unruled.pdf", new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string parallel = ConvertUntagged("t-cont-unruled.pdf", new PdfHtmlOptions { MaxDegreeOfParallelism = 8 });
        Assert.Equal(serial, parallel);
    }

    [Fact]
    public void CellTextIsEscapedAndNoScriptIsWritten()
    {
        byte[] pdf = StylePdf.Build([new StylePage([
            .. StylePdf.Lines(72, 720, 11, 14, "Helvetica-Bold", "Name                 Note                 Count"),
            .. StylePdf.Lines(72, 700, 11, 14, "Helvetica", "<script>x</script>         a & b                    1", "Ann                      \"q\" <b>                  22", "Bob                      plain                    333"),
        ])]);
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions());
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
    }

    private static string ConvertRealUntagged(string file)
    {
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(TestData.Of("eval", "files", file)), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        return PdfHtml.Convert(ms.ToArray(), new PdfHtmlOptions());
    }

    private static PdfHtmlTableCell Cell(int row, int col, string text, bool header = false) =>
        new(row, col, 1, 1, new PdfRectangle(col * 100, 0, col * 100 + 100, 10), header, text, []);

    private static PdfHtmlTable Part(int rows, int headerRows, Func<int, int, string> text)
    {
        var cells = new List<PdfHtmlTableCell>();
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                cells.Add(Cell(r, c, text(r, c), r < headerRows));
            }
        }

        return new PdfHtmlTable(new PdfRectangle(0, 0, 300, 700), rows, 3, cells, headerRows, 0, true, false, [(0, 100), (100, 200), (200, 300)], true, true);
    }

    [Fact]
    public void ARowCutByAPageBreakIsOneRowInTheJoinedTable()
    {
        PdfHtmlTable first = Part(3, 1, (r, c) => r == 0 ? "H" + c : "r" + r + "c" + c);
        PdfHtmlTable second = Part(2, 0, (r, c) => r == 0 ? (c == 0 ? "" : "more" + c) : "next" + c);
        Assert.True(PdfHtmlTables.Continues(first, second, out int repeated));
        Assert.Equal(0, PdfHtmlTables.ContinuationRow(first, second, repeated));
        PdfHtmlTable joined = PdfHtmlTables.Merge(first, second, repeated);
        Assert.Equal(4, joined.RowCount);
        Assert.Contains(joined.Cells, c => c.Row == 2 && c.Column == 1 && c.Text == "r2c1 more1");
        Assert.Contains(joined.Cells, c => c.Row == 3 && c.Column == 0 && c.Text == "next0");
    }

    [Fact]
    public void AFirstRowWithItsOwnFirstCellIsNotACutRow()
    {
        PdfHtmlTable first = Part(3, 1, (r, c) => "x" + r + c);
        PdfHtmlTable second = Part(2, 0, (r, c) => "y" + r + c);
        Assert.True(PdfHtmlTables.Continues(first, second, out int repeated));
        Assert.Equal(-1, PdfHtmlTables.ContinuationRow(first, second, repeated));
        Assert.Equal(5, PdfHtmlTables.Merge(first, second, repeated).RowCount);
    }

    [Fact]
    public void ARepeatedHeaderMakesTheEarlierRowsHeaderRowsToo()
    {
        PdfHtmlTable first = Part(4, 0, (r, c) => r == 0 ? "H" + c : "a" + r + c);
        PdfHtmlTable second = Part(3, 1, (r, c) => r == 0 ? "H" + c : "b" + r + c);
        Assert.True(PdfHtmlTables.Continues(first, second, out int repeated));
        Assert.Equal(1, repeated);
        PdfHtmlTable joined = PdfHtmlTables.Merge(first, second, repeated);
        Assert.Equal(1, joined.HeaderRowCount);
        Assert.Equal(6, joined.RowCount);
        Assert.All(joined.Cells.Where(c => c.Row == 0), c => Assert.True(c.IsHeader));
        Assert.All(joined.Cells.Where(c => c.Row > 0), c => Assert.False(c.IsHeader));
    }

    [Fact]
    public void ARealTableCutAcrossFourPagesIsOneTableWithItsCutRowsJoined()
    {
        string html = ConvertRealUntagged("rotated-04-gov084745.pdf");
        Assert.Equal(1, Count(html, "<table[ >]"));
        Assert.Equal(19, Count(html, "<tr[ >]"));
    }

    [Fact]
    public void ARealTableWithTwoHeaderRowsKeepsThemAsHeaderAcrossThePageBreak()
    {
        string html = ConvertRealUntagged("report-01-gov000331.pdf");
        // The header (two rows, spans) is in one thead, and the repeat on the next page is not written a second time.
        Assert.Equal(1, Count(html, "<th rowspan=\"2\" scope=\"col\"><span[^>]*>Location</span>"));
        Assert.Contains("<thead><tr><th rowspan=\"2\" scope=\"col\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void LabelColumnsAfterTheFirstAreRowHeadersToo()
    {
        // A table of facts laid out as label, value, label, value: the labels of both pairs are set in bold and are row headers.
        using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(TestData.Of("eval", "files", "cjk-05-zen20105292.pdf")), new PdfOpenOptions { AllowEditing = true });
        doc.RemoveTags();
        using var ms = new MemoryStream();
        doc.Save(ms);
        string html = PdfHtml.Convert(ms.ToArray(), new PdfHtmlOptions());
        foreach (string label in new[] { "著者", "バージョン", "所属", "開発フェーズ", "公開日", "ライセンス" })
        {
            Assert.Matches("<th[^>]*scope=\"row\"[^>]*>(?:<[^>]+>)*" + label + "<", html);
        }

        Assert.DoesNotMatch("<td[^>]*>(?:<[^>]+>)*(バージョン|開発フェーズ|公開日|ライセンス)<", html);
    }
}
