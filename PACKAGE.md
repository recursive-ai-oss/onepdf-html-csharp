# RecursiveAI.OnePdf.Html

Converts PDF files to HTML in .NET (and, with `RecursiveAI.OnePdf.Html.Render`, HTML to PDF): reflowing semantic HTML, or fixed-layout HTML that matches each page with selectable text over a page picture. The output contains no script and no remote references, and keeps only web, mail and in-document links.

```csharp
using OnePdf.Html;

string html = PdfHtml.Convert("report.pdf");
PdfHtml.Convert("report.pdf", "report.html", new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
```

Options cover page ranges, passwords, limits, parallel pages, a file per page, and images inline or as files. `PdfHtmlConverter` converts page by page into any `IPdfHtmlSink`.

Built on RecursiveAI.OnePdf, RecursiveAI.OneImage and RecursiveAI.OneHtml. `net10.0`, NativeAOT- and trim-compatible.

- Source and documentation: https://github.com/recursive-ai-oss/onepdf-html-csharp
- Licensed under MIT or Apache-2.0.
