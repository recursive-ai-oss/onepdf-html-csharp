# RecursiveAI.OnePdf.Html.Render

Converts HTML to a tagged PDF in .NET: a string, file, stream or URL in; bytes, a stream or a file out. Built on RecursiveAI.OneRender, which lays the HTML out for print and writes the PDF; this package adds what a converter API needs: page size, orientation and margins, running headers and footers with page numbers (text or HTML templates), link handling, an outline from the headings, metadata, and PDF/UA-1 and PDF/A-2a.

```csharp
using OnePdf.Html.Render;

byte[] pdf = HtmlToPdf.ConvertFile("report.html");
HtmlToPdf.ConvertFile("report.html", "report.pdf", new HtmlToPdfOptions
{
    PageSize = HtmlPageSize.Letter,
    Margins = HtmlMargins.FromMillimeters(20),
    Footer = HtmlHeaderFooter.PageXOfY(),
    Profile = HtmlPdfProfile.PdfA2aAndUA1,
});
```

Batches (`ConvertFiles`, `ConvertAll`) run in parallel, and each PDF equals the one-by-one result. `HtmlToPdfConverter` is the low level.

No script runs. A document reads files only below its input's folder, and reads the network only when the input is a URL or `HtmlNetworkOptions.Enabled` is set, over `http` and `https` with size, count, time and redirect limits and non-public addresses refused unless allowed. The same input and options give the same bytes: the converter never reads the clock.

This package does not depend on `RecursiveAI.OnePdf.Html`, so PDF to HTML users do not pull in a layout engine and its fonts. `net10.0`, NativeAOT- and trim-compatible.

- Guide: https://github.com/recursive-ai-oss/onepdf-html-csharp/blob/main/docs/html-to-pdf.md
- Source and documentation: https://github.com/recursive-ai-oss/onepdf-html-csharp
- Licensed under MIT or Apache-2.0. Third-party notices are in `THIRD-PARTY-NOTICES.md` in this package.
