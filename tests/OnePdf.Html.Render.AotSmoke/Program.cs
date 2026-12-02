using System;
using System.IO;
using System.Linq;
using OnePdf;
using OnePdf.Html.Render;

namespace OnePdf.Html.Render.AotSmoke;

/// <summary>Converts a small document under NativeAOT and reads the result back: pages, footer, outline, link, metadata and a refused resource.</summary>
internal static class Program
{
    private static int Main()
    {
        const string html = "<!DOCTYPE html><html lang=\"en\"><head><title>Smoke</title><meta name=\"author\" content=\"Tester\"><style>section{break-after:page}</style></head><body>"
            + "<section><h1>One</h1><p>Text with a <a href=\"https://example.org/\">link</a> and an <img src=\"missing.png\" alt=\"x\"> image.</p></section>"
            + "<section><h1>Two</h1><p>&lt;markup&gt; &amp; text</p></section></body></html>";
        var options = new HtmlToPdfOptions
        {
            PageSize = HtmlPageSize.Letter,
            Footer = HtmlHeaderFooter.PageXOfY(),
            Profile = HtmlPdfProfile.PdfA2aAndUA1,
        };
        HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromHtml(html));
        byte[] pdf = r.Bytes!;
        using PdfDocument doc = PdfDocument.Open(pdf);
        Require(r.PageCount == 2 && doc.Pages.Count == 2, "two pages");
        Require(doc.Info.Author == "Tester" && doc.Info.Title == "Smoke", "metadata");
        Require(doc.Outline.Count == 2 && doc.Outline[1].Title == "Two", "outline");
        Require(doc.Pages[0].Links.Any(l => l.Uri == "https://example.org/"), "link");
        Require(doc.Pages[1].ExtractText().Text.Contains("Page 2 of 2", StringComparison.Ordinal), "footer");
        Require(doc.Pages[1].ExtractText().Text.Contains("<markup> & text", StringComparison.Ordinal), "escaped text");
        Require(r.Diagnostics.Any(d => d.Code == "resource-refused"), "refused resource");
        Console.WriteLine($"ok: {pdf.Length} bytes, {r.PageCount} pages");
        return 0;
    }

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("AOT smoke failed: " + what);
        }
    }
}
