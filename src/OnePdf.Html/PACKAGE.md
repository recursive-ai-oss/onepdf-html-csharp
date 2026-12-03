# RecursiveAI.OnePdf.Html

Converts PDF files to HTML in .NET, in two modes: **semantic** HTML that reflows in reading order (headings, paragraphs, lists, tables, figures, links and notes, from the PDF's tags or inferred from its layout), or **fixed-layout** HTML that looks like the page, with selectable text in the PDF's own glyph shapes over SVG graphics and images.

```csharp
using OnePdf.Html;

string html = PdfHtml.Convert("report.pdf");
PdfHtml.Convert("report.pdf", "report.html", new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
```

Options cover page ranges, passwords, limits, parallel pages, one file or a file per page, images and fonts inline or as files, headers and footers (mark, keep or drop), form fields, annotations and fonts. `PdfHtmlConverter` converts page by page into any `IPdfHtmlSink`, and `IPdfHtmlTextSource` lets a page's text come from somewhere other than the PDF's text layer (see `RecursiveAI.OnePdf.Html.Ocr`).

The output contains no script and no remote references and keeps only web, mail and in-document links. The same input and options give the same bytes.

Built on RecursiveAI.OnePdf, OnePdf.Fonts, OneFont, OneImage, OneImage.Pdf and OneHtml. `net10.0`, NativeAOT- and trim-compatible, no native code. HTML to PDF is in `RecursiveAI.OnePdf.Html.Render`, the command line in `RecursiveAI.OnePdf.Html.Tool`.

- Guide: https://github.com/recursive-ai-oss/onepdf-html-csharp/blob/main/docs/pdf-to-html.md
- Source and documentation: https://github.com/recursive-ai-oss/onepdf-html-csharp
- Licensed under MIT or Apache-2.0. Third-party notices are in `THIRD-PARTY-NOTICES.md` in this package.
