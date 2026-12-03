using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>
/// Pages with so many stroked segments that drawing the page picture takes too long or too much memory: the converter decides from the page's
/// content, not from a clock, that the picture is not drawn, reports it, and still writes the page. Strokes that lie over themselves are drawn.
/// </summary>
public class RasterBudgetTests
{
    /// <summary>
    /// A nearly vertical line drawn as a staircase on a 0.074 pt grid, as digitised plots are: tiny steps out and back, so each stretch of the stroke lies
    /// over its neighbours. Older drawing engines took sixteen seconds for 6,000 points and
    /// half a minute and a gigabyte for 12,000; now it costs no more than a smooth path of the same length.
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

    /// <summary>The same wave as one path, long enough to pass the per-path limit.</summary>
    private static string LongPath() => Wave((int)RasterBudget.MaxPathSegments + 2000);

    private static string? Verdict(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return RasterBudget.Check(doc.Pages[0], CancellationToken.None);
    }

    /// <summary>A page that draws a form of ten thousand stroked segments a hundred and ten times: over a million segments, none of them in a long path.</summary>
    private static byte[] ManySegmentsPage()
    {
        var form = new StringBuilder("0.5 w 20 100 m\n");
        for (int i = 1; i <= 10_000; i++)
        {
            form.Append(CultureInfo.InvariantCulture, $"{20 + (i % 300)} {100 + ((i / 300) * 3)} l\n");
        }

        form.Append("S\n");
        var page = new StringBuilder();
        for (int i = 0; i < 110; i++)
        {
            page.Append("/X Do\n");
        }

        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /XObject << /X 5 0 R >> >> /Contents 4 0 R >>",
            RawPdf.Stream(string.Empty, page.ToString()),
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 400 800]", form.ToString()),
        ];
        return RawPdf.Assemble(bodies);
    }

    [Fact]
    public void AStaircaseOverItselfIsDrawnBecauseTheDrawingEngineHandlesIt()
    {
        // Thousands of points that lie over one another cost nothing extra: only the number of segments counts.
        Assert.Null(Verdict(ChartPage(Staircase(6000))));
        Assert.Null(Verdict(ChartPage(Staircase(12000))));
        Assert.Null(Verdict(ChartPage(Wave(6000))));
        Assert.Null(Verdict(ChartPage(string.Empty)));
    }

    [Fact]
    public void OneVeryLongStrokedPathIsTooCostlyToDraw()
    {
        string? why = Verdict(ChartPage(LongPath()));
        Assert.NotNull(why);
        Assert.Contains("stroked path of the page has", why, StringComparison.Ordinal);
    }

    [Fact]
    public void ManyStrokedSegmentsOnOnePageAreTooCostlyEvenWhenNoPathIsLong()
    {
        string? why = Verdict(ManySegmentsPage());
        Assert.NotNull(why);
        Assert.Contains("segments together", why, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVerdictIsTheSameEveryTime()
    {
        byte[] pdf = ChartPage(LongPath());
        Assert.Equal(Verdict(pdf), Verdict(pdf));
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(RasterBudget.Measure(doc.Pages[0], CancellationToken.None), RasterBudget.Measure(doc.Pages[0], CancellationToken.None));
    }

    [Fact]
    public void ADrawingOfCostlyStrokesIsLeftOutAndReportedInsteadOfTakingMinutes()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(LongPath()), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.DoesNotContain("<img", p.Html, StringComparison.Ordinal);
        Assert.Contains("A paragraph above the chart", p.Html, StringComparison.Ordinal);
        Assert.Contains(p.Diagnostics, static d => d.Code == "raster-failed" && d.Message.Contains("segments", StringComparison.Ordinal));
    }

    [Fact]
    public void AStaircaseIsDrawnAsAFigure()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(Staircase(6000)), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Matches("<figure[^>]*><img src=\"data:image/png;base64,", p.Html);
        Assert.DoesNotContain(p.Diagnostics, static d => d.Code == "raster-failed");
    }

    [Fact]
    public void FixedLayoutOfCostlyStrokesStillWritesThePageAsVectors()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(ChartPage(LongPath()), new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = 1 });
        PdfHtmlPage p = c.ConvertPage(0);
        Assert.Contains("<svg", p.Html, StringComparison.Ordinal);
        Assert.Contains("A paragraph above the chart", Regex.Replace(p.Html, "<[^>]+>", string.Empty), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageGetsNoPictureFromTheDocumentContext()
    {
        byte[] pdf = ChartPage(LongPath());
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions());
        var ctx = new DocumentContext(c.Document, c.Options, new InputData(pdf));
        Assert.Throws<OneImage.ImageLimitException>(() => ctx.RenderPage(0, 72, CancellationToken.None));
    }
}
