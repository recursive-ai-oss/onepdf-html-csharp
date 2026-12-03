using OnePdf;
using OnePdf.Text;

namespace OnePdf.Html.Render.Tests;

public class PageTests
{
    private const string Simple = "<!DOCTYPE html><html lang=\"en\"><head><title>T</title></head><body><p>Hello page</p></body></html>";

    private static (double W, double H) Size(byte[] pdf, int page = 0)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        PdfRectangle b = doc.Pages[page].MediaBox;
        return (b.Right - b.Left, b.Top - b.Bottom);
    }

    [Fact]
    public void DefaultsToA4()
    {
        (double w, double h) = Size(HtmlToPdf.ConvertHtml(Simple));
        Assert.Equal(595.3, w, 0);
        Assert.Equal(841.9, h, 0);
    }

    [Fact]
    public void PageSizeAndOrientation()
    {
        (double w, double h) = Size(HtmlToPdf.ConvertHtml(Simple, new HtmlToPdfOptions { PageSize = HtmlPageSize.Letter }));
        Assert.Equal((612, 792), (Math.Round(w), Math.Round(h)));

        (w, h) = Size(HtmlToPdf.ConvertHtml(Simple, new HtmlToPdfOptions { PageSize = HtmlPageSize.Letter, Orientation = HtmlPageOrientation.Landscape }));
        Assert.Equal((792, 612), (Math.Round(w), Math.Round(h)));

        // Orientation alone turns the A4 default; portrait on a landscape size turns it back.
        (w, h) = Size(HtmlToPdf.ConvertHtml(Simple, new HtmlToPdfOptions { Orientation = HtmlPageOrientation.Landscape }));
        Assert.True(w > h);
        (w, h) = Size(HtmlToPdf.ConvertHtml(Simple, new HtmlToPdfOptions { PageSize = new HtmlPageSize(1000, 500), Orientation = HtmlPageOrientation.Portrait }));
        Assert.Equal((375, 750), (Math.Round(w), Math.Round(h)));

        (w, h) = Size(HtmlToPdf.ConvertHtml(Simple, new HtmlToPdfOptions { PageSize = HtmlPageSize.FromMillimeters(100, 150) }));
        Assert.Equal((283, 425), (Math.Round(w), Math.Round(h)));
    }

    [Fact]
    public void DocumentPageRuleAppliesUnlessTheOptionsSayOtherwise()
    {
        const string html = "<!DOCTYPE html><html lang=\"en\"><head><title>T</title><style>@page{size:A5;margin:20mm}</style></head><body><p>Hello</p></body></html>";
        (double w, double h) = Size(HtmlToPdf.ConvertHtml(html));
        Assert.Equal((420, 595), (Math.Round(w), Math.Round(h)));

        (w, h) = Size(HtmlToPdf.ConvertHtml(html, new HtmlToPdfOptions { PageSize = HtmlPageSize.A4 }));
        Assert.Equal((595, 842), (Math.Round(w), Math.Round(h)));
    }

    private static double FirstWordLeft(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        return doc.Pages[0].ExtractText().Words.First(w => w.Text == "Hello").Bounds.Left;
    }

    private static (double Left, double Top) FirstWord(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        PdfRectangle b = doc.Pages[0].ExtractText().Words.First(w => w.Text == "Hello").Bounds;
        return (b.Left, doc.Pages[0].MediaBox.Top - b.Top);
    }

    [Fact]
    public void MarginsMoveTheContent()
    {
        const string html = "<!DOCTYPE html><html lang=\"en\"><head><title>T</title><style>body{margin:0}</style></head><body><p>Hello</p></body></html>";
        double none = FirstWordLeft(HtmlToPdf.ConvertHtml(html, new HtmlToPdfOptions { Margins = HtmlMargins.None }));
        double inch = FirstWordLeft(HtmlToPdf.ConvertHtml(html, new HtmlToPdfOptions { Margins = HtmlMargins.FromInches(1) }));
        double wide = FirstWordLeft(HtmlToPdf.ConvertHtml(html, new HtmlToPdfOptions { Margins = HtmlMargins.FromMillimeters(10, 10, 10, 40) }));
        double dflt = FirstWordLeft(HtmlToPdf.ConvertHtml(html));
        Assert.InRange(none, 0, 3);
        Assert.Equal(72, inch, 0);
        Assert.Equal(113.4, wide, 0);
        Assert.Equal(36, dflt, 0);
        (_, double top) = FirstWord(HtmlToPdf.ConvertHtml(html, new HtmlToPdfOptions { Margins = HtmlMargins.FromMillimeters(30, 10, 10, 10) }));
        Assert.InRange(top, 85, 100);
    }

    [Fact]
    public void ContentFlowsOverPages()
    {
        string html = Support.Sections(3);
        using PdfDocument doc = Support.Open(HtmlToPdf.ConvertHtml(html));
        Assert.Equal(3, doc.Pages.Count);
    }

    [Fact]
    public void BadSizesAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { PageSize = new HtmlPageSize(0, 100) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Margins = new HtmlMargins(-1, 0, 0, 0) }));
        Assert.Throws<ArgumentException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Profile = HtmlPdfProfile.PdfUA1, Tagged = false }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { RasterDpi = 5 }));
    }
}

public class HeaderFooterTests
{
    [Fact]
    public void PageNumberAndTotalOnEveryPage()
    {
        byte[] pdf = HtmlToPdf.ConvertHtml(Support.Sections(4), new HtmlToPdfOptions { Footer = HtmlHeaderFooter.PageXOfY() });
        using PdfDocument doc = Support.Open(pdf);
        Assert.Equal(4, doc.Pages.Count);
        for (int i = 0; i < 4; i++)
        {
            string text = Support.Flat(doc.Pages[i].ExtractText().Text);
            Assert.Contains($"Page {i + 1} of 4", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void HeaderTemplateWithTitleAndSidesAndStyle()
    {
        var options = new HtmlToPdfOptions
        {
            Header = new HtmlHeaderFooter
            {
                Left = "<b>Report</b> for &amp; you",
                Center = "<span class=\"title\"></span>",
                Right = "p. <span class=\"pageNumber\"></span>/<span class=\"totalPages\">x</span>",
                Style = "font-size: 12pt; color: #c00",
            },
            Margins = HtmlMargins.FromMillimeters(25),
        };
        byte[] pdf = HtmlToPdf.ConvertHtml(Support.Sections(2), options);
        using PdfDocument doc = Support.Open(pdf);
        PdfPageText second = doc.Pages[1].ExtractText();
        string text = Support.Flat(second.Text);
        Assert.Contains("Report for & you", text, StringComparison.Ordinal);
        Assert.Contains("Sections", text, StringComparison.Ordinal);
        Assert.True(text.Contains("p. 2/2", StringComparison.Ordinal), text);

        // The header sits in the top margin, above the body's heading; the footer text is absent.
        PdfRectangle header = second.Words.First(w => w.Text == "Report").Bounds;
        PdfRectangle heading = second.Words.First(w => w.Text == "Section").Bounds;
        Assert.True(header.Bottom > heading.Top);
    }

    [Fact]
    public void TemplateTextCannotBreakOutOfTheStyle()
    {
        var options = new HtmlToPdfOptions { Footer = HtmlHeaderFooter.Centered("a \"quoted\" </style><b>x</b> \\ end") };
        string text = Support.Flat(Support.Text(HtmlToPdf.ConvertHtml(Support.Sections(1), options)));
        Assert.Contains("a \"quoted\" x \\ end", text, StringComparison.Ordinal);
        Assert.Contains("Body text of section 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BadStyleOrTemplateIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Center = "x", Style = "color:red}</style>" } }));
        Assert.Throws<ArgumentException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Center = new string('x', 5000) } }));
    }

    [Fact]
    public void PageContentIsNotTouchedByMarginText()
    {
        byte[] with = HtmlToPdf.ConvertHtml(Support.Sections(1), new HtmlToPdfOptions { Footer = HtmlHeaderFooter.PageXOfY() });
        string text = Support.Flat(Support.Text(with));
        Assert.StartsWith("Section 1 Body text of section 1.", text, StringComparison.Ordinal);
    }
}
