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

    /// <summary>A tagged table over two pages. The second page repeats the header as plain text the tree does not cover (or, with <paramref name="echoAsRows"/>, as header cells of the same table).</summary>
    private static byte[] ContinuedTable(bool echoAsRows)
    {
        string p1 =
            "/TH <</MCID 0>> BDC BT /F1 11 Tf 72 700 Td (Name) Tj ET EMC\n" +
            "/TH <</MCID 1>> BDC BT /F1 11 Tf 200 700 Td (Qty) Tj ET EMC\n" +
            "/TD <</MCID 2>> BDC BT /F1 11 Tf 72 680 Td (Bolt) Tj ET EMC\n" +
            "/TD <</MCID 3>> BDC BT /F1 11 Tf 200 680 Td (4) Tj ET EMC\n";
        string p2 = echoAsRows
            ? "/TH <</MCID 0>> BDC BT /F1 11 Tf 72 700 Td (Name) Tj ET EMC\n/TH <</MCID 1>> BDC BT /F1 11 Tf 200 700 Td (Qty) Tj ET EMC\n/TD <</MCID 2>> BDC BT /F1 11 Tf 72 680 Td (Nut) Tj ET EMC\n/TD <</MCID 3>> BDC BT /F1 11 Tf 200 680 Td (7) Tj ET EMC\n"
            : "BT /F1 11 Tf 72 700 Td (Name) Tj 128 0 Td (Qty) Tj ET\n/TD <</MCID 0>> BDC BT /F1 11 Tf 72 680 Td (Nut) Tj ET EMC\n/TD <</MCID 1>> BDC BT /F1 11 Tf 200 680 Td (7) Tj ET EMC\n";
        string page2Parents = echoAsRows ? "[23 0 R 24 0 R 20 0 R 21 0 R]" : "[20 0 R 21 0 R]";
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 8 0 R /Lang (en) >>",
            "<< /Type /Pages /Kids [3 0 R 6 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /StructParents 0 >>",
            RawPdf.Stream(string.Empty, p1),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 7 0 R /StructParents 1 >>",
            RawPdf.Stream(string.Empty, p2),
            "<< /Type /StructTreeRoot /K 9 0 R /ParentTree << /Nums [0 [13 0 R 14 0 R 17 0 R 18 0 R] 1 " + page2Parents + "] >> >>",
            "<< /Type /StructElem /S /Document /P 8 0 R /K [10 0 R] >>",
            "<< /Type /StructElem /S /Table /P 9 0 R /K [11 0 R 15 0 R] >>",
            "<< /Type /StructElem /S /THead /P 10 0 R /K [12 0 R] >>",
            "<< /Type /StructElem /S /TR /P 11 0 R /K [13 0 R 14 0 R] >>",
            "<< /Type /StructElem /S /TH /P 12 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /TH /P 12 0 R /Pg 3 0 R /K 1 >>",
            "<< /Type /StructElem /S /TBody /P 10 0 R /K [16 0 R 19 0 R] >>",
            "<< /Type /StructElem /S /TR /P 15 0 R /K [17 0 R 18 0 R] >>",
            "<< /Type /StructElem /S /TD /P 16 0 R /Pg 3 0 R /K 2 >>",
            "<< /Type /StructElem /S /TD /P 16 0 R /Pg 3 0 R /K 3 >>",
            "<< /Type /StructElem /S /TR /P 15 0 R /K [20 0 R 21 0 R] >>",
            "<< /Type /StructElem /S /TD /P 19 0 R /Pg 6 0 R /K " + (echoAsRows ? "2" : "0") + " >>",
            "<< /Type /StructElem /S /TD /P 19 0 R /Pg 6 0 R /K " + (echoAsRows ? "3" : "1") + " >>",
            "<< /Type /StructElem /S /TR /P 11 0 R /K [23 0 R 24 0 R] >>",
            "<< /Type /StructElem /S /TH /P 22 0 R /Pg 6 0 R /K 0 >>",
            "<< /Type /StructElem /S /TH /P 22 0 R /Pg 6 0 R /K 1 >>",
        ];
        if (echoAsRows)
        {
            bodies[10] = "<< /Type /StructElem /S /THead /P 10 0 R /K [12 0 R 22 0 R] >>";
        }

        return RawPdf.Assemble(bodies);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARepeatedHeaderOnTheNextPageIsOneTableWithOneHeader(bool echoAsRows)
    {
        string html = PdfHtml.Convert(ContinuedTable(echoAsRows), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.Equal(1, Regex.Count(html, "<table[ >]"));
        Assert.Equal(1, Regex.Count(html, ">Name<"));
        Assert.Contains("Nut", html, StringComparison.Ordinal);
        Assert.Contains("Bolt", html, StringComparison.Ordinal);
    }

    [Fact]
    public void OutputIsIdenticalSerialAndParallel()
    {
        string a = PdfHtml.Convert(Pdf(), new PdfHtmlOptions { MaxDegreeOfParallelism = 1 });
        string b = PdfHtml.Convert(Pdf(), new PdfHtmlOptions { MaxDegreeOfParallelism = 4 });
        Assert.Equal(a, b);
    }

    [Fact]
    public void TextTheTreeLeftOutStaysInsideTheSectionItStandsIn()
    {
        string content =
            "/P <</MCID 0>> BDC BT /F1 11 Tf 72 700 Td (First in section one.) Tj ET EMC\n" +
            "BT /F1 11 Tf 72 670 Td (Loose between the two.) Tj ET\n" +
            "/P <</MCID 1>> BDC BT /F1 11 Tf 72 640 Td (Second in section one.) Tj ET EMC\n" +
            "/P <</MCID 2>> BDC BT /F1 11 Tf 72 500 Td (Only one in section two.) Tj ET EMC\n";
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 6 0 R /Lang (en) >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /StructParents 0 >>",
            RawPdf.Stream(string.Empty, content),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [10 0 R 11 0 R 12 0 R]] >> >>",
            "<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R 9 0 R] >>",
            "<< /Type /StructElem /S /Sect /P 7 0 R /K [10 0 R 11 0 R] >>",
            "<< /Type /StructElem /S /Sect /P 7 0 R /K [12 0 R] >>",
            "<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K 1 >>",
            "<< /Type /StructElem /S /P /P 9 0 R /Pg 3 0 R /K 2 >>",
        ];
        string html = PdfHtml.Convert(RawPdf.Assemble(bodies), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.Matches(new Regex("<section[^>]*>(?:(?!</section>).)*First in section one\\.(?:(?!</section>).)*Loose between the two\\.(?:(?!</section>).)*Second in section one\\.(?:(?!</section>).)*</section>", RegexOptions.Singleline), html);
        Assert.Matches(new Regex("Loose between the two\\..*Second in section one\\.", RegexOptions.Singleline), html);
    }
}
