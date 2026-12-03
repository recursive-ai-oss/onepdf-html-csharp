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
}
