using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

/// <summary>Tables given by the structure tree: the tree decides the cells, including the ones with nothing in them.</summary>
public class TaggedTableTests
{
    /// <summary>A header row of three cells and a data row whose first two cells are empty (no marked content), then a value.</summary>
    private static byte[] EmptyCells()
    {
        string content =
            "/TH <</MCID 0>> BDC BT /F1 11 Tf 72 700 Td (Sex) Tj ET EMC\n" +
            "/TH <</MCID 1>> BDC BT /F1 11 Tf 172 700 Td (Colour) Tj ET EMC\n" +
            "/TH <</MCID 2>> BDC BT /F1 11 Tf 272 700 Td (Name) Tj ET EMC\n" +
            "/TD <</MCID 3>> BDC BT /F1 11 Tf 272 680 Td (Mare) Tj ET EMC\n" +
            "/TD <</MCID 4>> BDC BT /F1 11 Tf 72 660 Td (Stud) Tj ET EMC\n" +
            "/TD <</MCID 5>> BDC BT /F1 11 Tf 172 660 Td (Bay) Tj ET EMC\n";
        List<string> bodies =
        [
            "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 6 0 R /Lang (en) >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /StructParents 0 >>",
            RawPdf.Stream(string.Empty, content),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [10 0 R 11 0 R 12 0 R 14 0 R 17 0 R 18 0 R]] >> >>",
            "<< /Type /StructElem /S /Table /P 6 0 R /Pg 3 0 R /K [8 0 R 9 0 R 13 0 R] >>",
            "<< /Type /StructElem /S /TR /P 7 0 R /Pg 3 0 R /K [10 0 R 11 0 R 12 0 R] >>",
            "<< /Type /StructElem /S /TR /P 7 0 R /Pg 3 0 R /K [15 0 R 16 0 R 14 0 R] >>",
            "<< /Type /StructElem /S /TH /P 8 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /TH /P 8 0 R /Pg 3 0 R /K 1 >>",
            "<< /Type /StructElem /S /TH /P 8 0 R /Pg 3 0 R /K 2 >>",
            "<< /Type /StructElem /S /TR /P 7 0 R /Pg 3 0 R /K [17 0 R 18 0 R 19 0 R] >>",
            "<< /Type /StructElem /S /TD /P 9 0 R /Pg 3 0 R /K 3 >>",
            "<< /Type /StructElem /S /TD /P 9 0 R /Pg 3 0 R >>",
            "<< /Type /StructElem /S /TD /P 9 0 R /Pg 3 0 R >>",
            "<< /Type /StructElem /S /TD /P 13 0 R /Pg 3 0 R /K 4 >>",
            "<< /Type /StructElem /S /TD /P 13 0 R /Pg 3 0 R /K 5 >>",
            "<< /Type /StructElem /S /TD /P 13 0 R /Pg 3 0 R >>",
        ];
        return RawPdf.Assemble(bodies);
    }

    private static List<List<string>> Rows(string html)
    {
        var rows = new List<List<string>>();
        foreach (Match tr in Regex.Matches(html, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var cells = new List<string>();
            foreach (Match td in Regex.Matches(tr.Groups[1].Value, "<t[dh][^>]*>(.*?)</t[dh]>", RegexOptions.Singleline))
            {
                cells.Add(Regex.Replace(td.Groups[1].Value, "<[^>]+>", string.Empty).Trim());
            }

            rows.Add(cells);
        }

        return rows;
    }

    [Fact]
    public void ACellWithNothingInItKeepsItsPlaceInTheRow()
    {
        string html = PdfHtml.Convert(EmptyCells(), new PdfHtmlOptions { Fonts = PdfHtmlFontMode.CssFamilies });
        List<List<string>> rows = Rows(html);
        Assert.Equal(3, rows.Count);
        Assert.Equal(["Sex", "Colour", "Name"], rows[0]);
        Assert.Equal(["", "", "Mare"], rows[1]);
        Assert.Equal(["Stud", "Bay", ""], rows[2]);
    }
}
