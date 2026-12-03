using OnePdf;
using OnePdf.Text;

namespace OnePdf.Html.Render.Tests;

/// <summary>Header and footer templates that hold HTML: logos, two-column footers and styled page numbers, carried by running elements.</summary>
public class HtmlTemplateTests
{
    private const string Header = "<div style=\"display:flex;justify-content:space-between;align-items:center\"><img src=\"logo.png\" width=\"24\" height=\"24\" alt=\"Logo\"><b class=\"strong\">Report <span class=\"title\"></span></b></div>";
    private const string Footer = "<div style=\"display:flex;justify-content:space-between\"><span class=\"left\">Left foot</span><span class=\"right\">Page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span></span></div>";

    private static int Images(PdfPage page)
    {
        int n = 0;
        PdfDictionary? xobjects = page.Resources?.GetDictionary("XObject");
        if (xobjects is null)
        {
            return 0;
        }

        foreach (string key in xobjects.Keys)
        {
            if (xobjects.Get(key) is PdfStream s && s.Dictionary.GetName("Subtype") == "Image")
            {
                n++;
            }
        }

        return n;
    }

    private static string Folder(out string index)
    {
        string dir = Support.NewDir();
        File.WriteAllBytes(Path.Combine(dir, "logo.png"), Support.Png);
        index = Path.Combine(dir, "index.html");
        File.WriteAllText(index, Support.Sections(3));
        return dir;
    }

    [Fact]
    public void LogoAndTwoColumnFooterOnEveryPage()
    {
        string dir = Folder(out string index);
        try
        {
            var options = new HtmlToPdfOptions
            {
                Header = new HtmlHeaderFooter { Html = Header },
                Footer = new HtmlHeaderFooter { Html = Footer },
                Margins = HtmlMargins.FromMillimeters(25),
                Title = "Quarterly",
            };
            HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(index));
            using PdfDocument doc = Support.Open(r.Bytes!);
            Assert.Equal(3, doc.Pages.Count);
            for (int i = 0; i < 3; i++)
            {
                Assert.True(Images(doc.Pages[i]) >= 1, "the logo is on page " + (i + 1));
                PdfPageText text = doc.Pages[i].ExtractText();
                string flat = Support.Flat(text.Text);
                Assert.Contains("Left foot", flat, StringComparison.Ordinal);
                Assert.Contains($"Page {i + 1} of 3", flat, StringComparison.Ordinal);
                Assert.Contains("Report Quarterly", flat, StringComparison.Ordinal);

                // Two columns: the page number sits to the right of the left-hand text, both in the bottom margin.
                PdfRectangle left = text.Words.First(w => w.Text == "Left").Bounds;
                PdfRectangle number = text.Words.First(w => w.Text == "Page").Bounds;
                Assert.True(number.Left > left.Right + 100, "right column: " + number + " vs " + left);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TaggedOutputWithHtmlTemplatesPassesPdfUa()
    {
        string dir = Folder(out string index);
        try
        {
            var options = new HtmlToPdfOptions
            {
                Profile = HtmlPdfProfile.PdfUA1,
                Header = new HtmlHeaderFooter { Html = Header },
                Footer = new HtmlHeaderFooter { Html = Footer },
                Margins = HtmlMargins.FromMillimeters(25),
                Title = "Quarterly",
            };
            byte[] pdf = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(index)).Bytes!;
            using (PdfDocument doc = Support.Open(pdf))
            {
                Assert.Empty(doc.CheckPdfUA());
            }

            Assert.Empty(Support.VeraPdf(pdf, "ua1"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SlotTemplatesWithMarkupAreDrawnAsHtml()
    {
        string dir = Folder(out string index);
        try
        {
            var options = new HtmlToPdfOptions
            {
                Header = new HtmlHeaderFooter { Left = "<img src=\"logo.png\" width=\"20\" height=\"20\">", Right = "<i class=\"d\">Draft</i>" },
                Margins = HtmlMargins.FromMillimeters(25),
            };
            HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(index));
            using PdfDocument doc = Support.Open(r.Bytes!);
            for (int i = 0; i < doc.Pages.Count; i++)
            {
                Assert.True(Images(doc.Pages[i]) >= 1);
                Assert.Contains("Draft", doc.Pages[i].ExtractText().Text, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ARemoteImageInATemplateIsRefusedWithTheNetworkOff()
    {
        using var server = new TestServer();
        server.Add("/logo.png", "image/png", Support.Png);
        var options = new HtmlToPdfOptions
        {
            Header = new HtmlHeaderFooter { Html = "<img src=\"" + server.Base + "/logo.png\" width=\"20\" height=\"20\"> Head" },
            Margins = HtmlMargins.FromMillimeters(25),
        };
        HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromHtml(Support.Sections(1)));
        Assert.Empty(server.Requests);
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-refused");
        Assert.Contains("Head", Support.Text(r.Bytes!), StringComparison.Ordinal);
    }

    [Fact]
    public void DateShowsOnlyWhenTheCallerSuppliesIt()
    {
        const string template = "<span class=\"date\"></span> end";
        string without = Support.Flat(Support.Text(HtmlToPdf.ConvertHtml(Support.Sections(1), new HtmlToPdfOptions { Footer = HtmlHeaderFooter.Centered(template) })));
        Assert.DoesNotContain("2026", without, StringComparison.Ordinal);
        string with = Support.Flat(Support.Text(HtmlToPdf.ConvertHtml(Support.Sections(1), new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Center = template, Date = "2026-12-02" } })));
        Assert.Contains("2026-12-02 end", with, StringComparison.Ordinal);
        string rich = Support.Flat(Support.Text(HtmlToPdf.ConvertHtml(Support.Sections(1), new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Html = "<div class=\"x\"><span class=\"date\"></span> end</div>", Date = "2026-12-03" } })));
        Assert.Contains("2026-12-03 end", rich, StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptsAndHandlersInATemplateAreDropped()
    {
        var options = new HtmlToPdfOptions
        {
            Footer = new HtmlHeaderFooter { Html = "<div class=\"x\" onclick=\"alert(1)\">Safe<script>alert(2)</script><style>body{display:none}</style> text</div>" },
        };
        string text = Support.Flat(Support.Text(HtmlToPdf.ConvertHtml(Support.Sections(1), options)));
        Assert.Contains("Safe text", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alert", text, StringComparison.Ordinal);
        Assert.Contains("Body text of section 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void HtmlCannotBeCombinedWithSlotsAndIsBounded()
    {
        Assert.Throws<ArgumentException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Html = "<p>a</p>", Center = "b" } }));
        Assert.Throws<ArgumentException>(() => new HtmlToPdfConverter(new HtmlToPdfOptions { Footer = new HtmlHeaderFooter { Html = new string('x', HtmlHeaderFooter.MaxHtmlLength + 1) } }));
    }

    [Fact]
    public void TextOnlyTemplatesStillUseTheCssPath()
    {
        Assert.False(TemplateMarkup.IsRich("Page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span>"));
        Assert.False(TemplateMarkup.IsRich("<b>Report</b> for &amp; you<br>again"));
        Assert.True(TemplateMarkup.IsRich("<img src=\"a.png\">"));
        Assert.True(TemplateMarkup.IsRich("<span style=\"color:red\">x</span>"));
        Assert.True(TemplateMarkup.IsRich("<table><tr><td>x</td></tr></table>"));
    }
}
