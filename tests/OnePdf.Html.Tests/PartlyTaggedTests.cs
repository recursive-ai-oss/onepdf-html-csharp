using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>A page whose structure tree covers only part of it: tagged blocks keep their roles, the rest is inferred and put among them, small pictures stay in their line and drawn figures get a picture.</summary>
public class PartlyTaggedTests
{
    private static byte[] Pdf()
    {
        string content =
            "/P <</MCID 0>> BDC BT /F1 11 Tf 72 700 Td (Tagged paragraph one.) Tj ET EMC\n" +
            "/P <</MCID 1>> BDC BT /F1 11 Tf 72 660 Td (Value) Tj ET q 8 0 0 8 120 660 cm /Im1 Do Q EMC\n" +
            "BT /F1 11 Tf 72 600 Td (Loose text outside the tags.) Tj ET\n" +
            "/Figure <</MCID 2>> BDC 0.8 g 72 100 120 80 re f 0 0 1 rg 90 120 40 40 re f EMC\n";
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 7 0 R /Lang (en) >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> /XObject << /Im1 6 0 R >> >> /Contents 4 0 R /StructParents 0 >>",
            RawPdf.Stream(string.Empty, content),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode", "FF0000 00FF00 0000FF FFFF00>"),
            "<< /Type /StructTreeRoot /K 8 0 R /ParentTree << /Nums [0 [9 0 R 10 0 R 11 0 R]] >> >>",
            "<< /Type /StructElem /S /Document /P 7 0 R /K [9 0 R 10 0 R 11 0 R] >>",
            "<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K 1 >>",
            "<< /Type /StructElem /S /Figure /P 8 0 R /Pg 3 0 R /Alt (A chart) /K 2 >>",
        ];
        return RawPdf.Assemble(bodies);
    }

    private static string Html() => PdfHtml.Convert(Pdf(), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });

    [Fact]
    public void UntaggedTextIsPlacedAmongTheTaggedBlocksByReadingOrder()
    {
        string html = Html();
        int tagged = html.IndexOf("Tagged paragraph one.", StringComparison.Ordinal);
        int loose = html.IndexOf("Loose text outside the tags.", StringComparison.Ordinal);
        int figure = html.IndexOf("<figure", StringComparison.Ordinal);
        Assert.True(tagged >= 0 && loose > tagged && figure > loose, $"order {tagged} {loose} {figure}");
        Assert.Matches("<p[^>]*>Loose text outside the tags\\.</p>", html);
    }

    [Fact]
    public void ASmallPictureInALineStaysInItsParagraph()
    {
        string html = Html();
        Assert.Matches(new Regex("<p[^>]*>Value <img[^>]*></p>"), html);
    }

    [Fact]
    public void ADrawnFigureGetsAPictureAndItsAltText()
    {
        string html = Html();
        Assert.Matches(new Regex("<figure[^>]*><img[^>]*alt=\"A chart\""), html);
    }

    [Fact]
    public void TheFigurePictureShowsTheFigureAreaNotAnotherPartOfThePage()
    {
        // The figure is low on the page, so a crop taken with the vertical axis the wrong way up would show white paper.
        Match m = Regex.Match(Html(), "<figure[^>]*><img src=\"data:image/png;base64,([^\"]+)\"");
        Assert.True(m.Success);
        using var ms = new MemoryStream(Convert.FromBase64String(m.Groups[1].Value));
        OneImage.Image img = OneImage.Image.Load(ms);
        bool blue = img.ToArray<OneImage.Rgba32>().Any(static p => p.B > 200 && p.R < 60 && p.G < 60);
        Assert.True(blue);
    }

    [Fact]
    public void OutputIsIdenticalSerialAndParallel()
    {
        string a = PdfHtml.Convert(Pdf(), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string b = PdfHtml.Convert(Pdf(), new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        Assert.Equal(a, b);
    }
}
