using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// Pages whose strokes lie over themselves so often that drawing the page picture takes minutes and gigabytes: the converter decides from the page's
/// content, not from a clock, that the picture is not drawn, reports it, and still writes the page.
/// </summary>
public class RasterBudgetTests
{
    /// <summary>
    /// A nearly vertical line drawn as a staircase on a 0.074 pt grid, as digitised plots are: tiny steps out and back, so each stretch of the stroke lies
    /// over its neighbours. The cost of drawing it grows much faster than its length: with larger hops between the steps, 3,000 points take two
    /// seconds, 6,000 sixteen and 12,000 more than half a minute and a gigabyte.
    /// </summary>
    private static string Staircase(int points, double x0 = 180, double y0 = 396)
    {
        const double Grid = 0.074;
        var sb = new StringBuilder();
        double x = x0;
        double y = y0;
        uint seed = 12345;
        int Next(int n)
        {
            seed = (seed * 1103515245) + 12345;
            return (int)((seed >> 16) % (uint)n);
        }

        sb.Append(CultureInfo.InvariantCulture, $"0.75 w 1 j {x:F3} {y:F3} m\n");
        int made = 1;
        double[] hops = [0.01, 0.02, 0.03, 0.05];
        while (made < points)
        {
            int reps = 2 + (Next(3) * 2);
            for (int i = 0; i < reps && made < points; i++)
            {
                x += Grid;
                y += 0.005;
                sb.Append(CultureInfo.InvariantCulture, $"{x:F3} {y:F3} l\n");
                x -= Grid;
                y += 0.005;
                sb.Append(CultureInfo.InvariantCulture, $"{x:F3} {y:F3} l\n");
                made += 2;
            }

            y += hops[Next(hops.Length)];
            sb.Append(CultureInfo.InvariantCulture, $"{x:F3} {y:F3} l\n");
            made++;
        }

        sb.Append("S\n");
        return sb.ToString();
    }

    /// <summary>A smooth wave of the same number of segments: long paths are not what is costly.</summary>
    private static string Wave(int points)
    {
        var sb = new StringBuilder("0.75 w 1 j 20 300 m\n");
        for (int i = 1; i < points; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{20 + (i * 0.07):F3} {300 + (60 * Math.Sin(i * 0.01)):F3} l\n");
        }

        sb.Append("S\n");
        return sb.ToString();
    }

    private static byte[] ChartPage(string line)
    {
        var content = new StringBuilder();
        content.Append("BT /F1 11 Tf 72 700 Td (A paragraph above the chart that says what it shows.) Tj ET\n");
        content.Append("1 w 0 0 1 RG\n");
        for (int i = 0; i < 8; i++)
        {
            int x = 100 + (i * 20);
            content.Append(CultureInfo.InvariantCulture, $"{x} 400 m {x + 18} {430 + ((i % 3) * 12)} l S\n");
        }

        content.Append(line);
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

    private static string? Verdict(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return RasterBudget.Check(doc.Pages[0], CancellationToken.None);
    }

    [Fact]
    public void AStaircaseOfSixThousandPointsIsTooCostlyToDraw()
    {
        string? why = Verdict(ChartPage(Staircase(6000)));
        Assert.NotNull(why);
        Assert.Contains("lies over itself", why, StringComparison.Ordinal);
    }

    [Fact]
    public void AShortStaircaseAndSmoothLongPathsAreDrawn()
    {
        Assert.Null(Verdict(ChartPage(Staircase(500))));
        // Thousands of segments that do not lie over one another: the same count as the staircase, and cheap.
        Assert.Null(Verdict(ChartPage(Wave(6000))));
        Assert.Null(Verdict(ChartPage("")));
    }

    [Fact]
    public void ManyStrokedSegmentsOnOnePageAreTooCostlyEvenWhenNoPathIsLong()
    {
        var sb = new StringBuilder("0.5 w\n");
        for (int i = 0; i < 4500; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{20 + (i % 300)} {50 + (i / 300 * 40)} m");
            for (int k = 1; k <= 100; k++)
            {
                sb.Append(CultureInfo.InvariantCulture, $" {20 + (i % 300) + (k * 0.2):F2} {50 + (i / 300 * 40)} l");
            }

            sb.Append(" S\n");
        }

        string? why = Verdict(ChartPage(sb.ToString()));
        Assert.NotNull(why);
        Assert.Contains("segments together", why, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVerdictIsTheSameEveryTime()
    {
        byte[] pdf = ChartPage(Staircase(6000));
        Assert.Equal(Verdict(pdf), Verdict(pdf));
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(RasterBudget.Measure(doc.Pages[0], CancellationToken.None), RasterBudget.Measure(doc.Pages[0], CancellationToken.None));
    }

    [Fact]
    public void ADrawingOfCostlyStrokesIsLeftOutAndReportedInsteadOfTakingMinutes()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(Staircase(6000)), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.DoesNotContain("<img", p.Html, StringComparison.Ordinal);
        Assert.Contains("A paragraph above the chart", p.Html, StringComparison.Ordinal);
        Assert.Contains(p.Diagnostics, static d => d.Code == "raster-failed" && d.Message.Contains("lies over itself", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSameDrawingWithFewerPointsIsStillCutFromThePage()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(Staircase(500)), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Matches("<figure[^>]*><img src=\"data:image/png;base64,", p.Html);
        Assert.DoesNotContain(p.Diagnostics, static d => d.Code == "raster-failed");
    }

    [Fact]
    public void FixedLayoutOfCostlyStrokesStillWritesThePageAsVectors()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(Staircase(6000)), new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Contains("<svg", p.Html, StringComparison.Ordinal);
        Assert.Contains("A paragraph above the chart", Regex.Replace(p.Html, "<[^>]+>", string.Empty), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageGetsNoPictureFromTheDocumentContext()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(Staircase(6000)), new PdfHtmlOptions());
        var ctx = new DocumentContext(c.Document, c.Options, new InputData(ChartPage(Staircase(6000))));
        Assert.Throws<OneImage.ImageLimitException>(() => ctx.RenderPage(0, 72, CancellationToken.None));
    }
}
