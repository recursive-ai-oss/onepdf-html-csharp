namespace OnePdf.Html.Tests;

/// <summary>Pages whose picture is expensive or cannot be drawn: the converter bounds the work and reports, and still writes the page.</summary>
public class PageRasterTests
{
    [Fact]
    public void ThousandsOfOverlappingPatternCellsCutAtMostTheBudgetOfPieces()
    {
        // 4,335 elements of this page (a tiling pattern whose cells overlap) fall back to the page picture. Each one used to be cropped and encoded on its own,
        // which took twenty seconds under load and used up the page's assets before its fonts were written.
        using PdfHtmlConverter c = PdfHtmlConverter.Open(TestData.Of("govdocs", "126465.pdf"), new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Contains(p.Diagnostics, static d => d.Code == "raster-limit" && d.Severity == PdfSeverity.Warning);
        Assert.DoesNotContain(p.Diagnostics, static d => d.Code == "asset-limit");
        Assert.True(System.Text.RegularExpressions.Regex.Count(p.Html, "<image href=\"data:image") <= 256);
    }

    [Fact]
    public void ADrawingFailureWhileCuttingAFigureLeavesTheFigureOut()
    {
        // A transform in the page leaves the finite range; the picture is drawn lazily, so the failure shows while a figure is encoded.
        using PdfHtmlConverter c = PdfHtmlConverter.Open(TestData.Of("govdocs", "336939.pdf"), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(2);
        Assert.False(string.IsNullOrEmpty(p.Html));
        Assert.Contains(p.Diagnostics, static d => d.Code == "raster-failed");
    }

    [Fact]
    public void AnAbsurdGlyphWidthDoesNotFailThePage()
    {
        // The file's widths are far beyond any real glyph; the text font's glyph programs store an advance in 16 bits, and one such width used to fail the whole file.
        string html = PdfHtml.Convert(TestData.Of("govdocs", "462808.pdf"), new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = 1 });
        Assert.Contains("<section", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0xFFFE, true)]
    [InlineData(0xFFFF, true)]
    [InlineData(0x1FFFE, true)]
    [InlineData(0x10FFFF, true)]
    [InlineData(0xFDD0, true)]
    [InlineData(0x110000, true)]
    [InlineData(0x41, false)]
    [InlineData(0x1F600, false)]
    public void CodePointsNoFontCanMapAreMappedPrivately(int cp, bool expected)
    {
        // A noncharacter as a glyph's text used to fail the font build, and with it the whole file.
        Assert.Equal(expected, FixedTextPage.Unsafe(cp));
    }
}
