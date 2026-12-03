# OnePdf.Html

Convert PDF files to HTML in .NET, in two modes: reflowing semantic HTML, or fixed-layout HTML that looks like the page. Pure managed code on [OnePDF](https://github.com/recursive-ai-oss/onepdf-csharp), [OneImage](https://github.com/recursive-ai-oss/oneimage-csharp) and [OneHtml](https://github.com/recursive-ai-oss/onehtml-csharp); `net10.0`, NativeAOT- and trim-compatible, no native code.

| Package | What it is |
|---|---|
| `RecursiveAI.OnePdf.Html` | The converter. |
| `RecursiveAI.OnePdf.Html.Ocr` | A text source that recognises text on scanned pages and pages with a broken text layer. |
| `RecursiveAI.OnePdf.Html.Render` | HTML to PDF, the other direction: a string, file, stream or URL in, a tagged PDF out. Built on [OneRender](https://github.com/recursive-ai-oss/onerender-csharp). |
| `RecursiveAI.OnePdf.Html.Tool` | The `onepdf-html` command-line tool, both directions (`dotnet tool install -g RecursiveAI.OnePdf.Html.Tool`). |

## Use

```csharp
using OnePdf.Html;

string html = PdfHtml.Convert("report.pdf");                                   // reflowing HTML, as text
PdfHtml.Convert("report.pdf", "report.html",                                    // fixed-layout pages, one file
    new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
PdfHtml.Convert("report.pdf", "pages",                                          // a file per page, images as files
    new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files,
                         PageRanges = PdfHtmlPageRanges.Parse("1-10") });
```

Per-page control and custom output go through `PdfHtmlConverter`:

```csharp
using PdfHtmlConverter converter = PdfHtmlConverter.Open("report.pdf", new PdfHtmlOptions { Password = "secret" });
PdfHtmlPage page = converter.ConvertPage(0);             // one page: HTML fragment, assets, diagnostics
converter.ConvertTo(mySink, cancellationToken);          // any IPdfHtmlSink; pages arrive in order
foreach (PdfHtmlDiagnostic d in converter.Diagnostics) { /* repairs and dropped content */ }
```

Command line:

```
onepdf-html report.pdf                       # report.html beside the input
onepdf-html report.pdf --mode fixed -o out.html
onepdf-html report.pdf --per-page --assets files --pages 1-5
```

The dotnet tool starts a .NET runtime for every run, and a short document spends most of its time compiling code (about 0.2 s for two fixed-layout pages). For scripts that convert many small files, publish the tool as a native executable, which starts in a few milliseconds and writes the same bytes: `dotnet publish src/OnePdf.Html.Tool -c Release -r linux-x64 -p:PublishAot=true -o out` (about 48 MB, no .NET needed on the target; use the runtime identifier of the machine it runs on).

## HTML to PDF

`RecursiveAI.OnePdf.Html.Render` is a separate package, so PDF to HTML users do not pull in a layout engine and its fonts.

```csharp
using OnePdf.Html.Render;

byte[] pdf = HtmlToPdf.ConvertFile("report.html");                              // relative CSS, images and fonts load from the file's folder
HtmlToPdf.ConvertFile("report.html", "report.pdf", new HtmlToPdfOptions
{
    PageSize = HtmlPageSize.Letter, Orientation = HtmlPageOrientation.Landscape, Margins = HtmlMargins.FromMillimeters(20),
    Header = new HtmlHeaderFooter { Left = "Quarterly report", Right = "<span class=\"title\"></span>" },
    Footer = HtmlHeaderFooter.PageXOfY(),                                         // "Page 3 of 12" on every page
    Profile = HtmlPdfProfile.PdfA2aAndUA1,                                         // PDF/A-2a and PDF/UA-1, checked by veraPDF in the tests
});
byte[] fromUrl = HtmlToPdf.ConvertUrl("https://example.org/page.html");           // the page and its resources are fetched
IReadOnlyList<HtmlToPdfBatchItem> batch = HtmlToPdf.ConvertFiles(files, "out");   // in parallel; each PDF equals the one-by-one result
```

`HtmlToPdfConverter` is the low level: it converts any `HtmlSource` (string, bytes, stream, file or URL) into a stream, a file or bytes, and returns the page count and diagnostics. Options cover page size, orientation and margins (which win over the document's `@page` rule once set), running headers and footers (templates with `pageNumber`, `totalPages`, `title` and `date`; HTML templates with images and layout through `HtmlHeaderFooter.Html`), link handling (web and in-document links by default), an outline from the headings (on by default), metadata (from the options, else the HTML's `title` and `meta`), tagging, PDF/UA-1 and PDF/A-2a, and OneRender's fonts and layout hooks.

Safe by construction: no script runs. A document reads files only below its input's folder (`../`, absolute paths and links that point out are refused with a diagnostic) and nothing over the network unless the input is a URL or `HtmlNetworkOptions.Enabled` is set. Network access is `http`/`https` only, with size, count, time and redirect limits, and loopback, link-local and private addresses are refused unless allowed; the address is checked on the connection that is made. The same input and options give the same bytes: no clock is read, so set `CreationDate` if you want a date.

```
onepdf-html report.html                          # report.pdf beside the input
onepdf-html https://example.org/ -o page.pdf --page-size A4 --landscape --page-numbers --profile ua1
onepdf-html a.html b.html -o out/                # several files in parallel
cat page.html | onepdf-html - -o page.pdf
```

## The two modes

- **Semantic**: reflowing, accessible HTML in reading order. A tagged PDF's structure tree gives the structure (headings, lists, tables, figures with alt text, captions, notes); an untagged one gets headings from the outline and the type, de-hyphenated paragraphs, nested lists, footnotes linked both ways, figures, links, form fields and annotations. Tables in untagged files are found from their rules, fills and aligned text (ruled and unruled, with spans and header rows), and a paragraph or table a page break cuts is written once. Headers and footers can be marked, kept or dropped (`HeadersAndFooters`), page boundaries are markers or sections (`PageBoundaries`), form fields are text or controls (`FormFields`), right-to-left blocks carry `dir`, and the document title, language and metadata go in `head`.
- **Fixed layout**: each page is a box of the page's size with a picture of the page behind it and the page's text over it as transparent, positioned, selectable words, so selecting and copying gives the page's text. Pictures are PNG, inline or as files.

## Safe by construction

PDF files are untrusted input and HTML is executable in a browser, so the output is built to be inert:

- It never contains script, and never refers to a remote resource. Nothing is fetched.
- All text and attribute values are escaped by one serialiser (OneHtml's).
- Only `http`, `https`, `mailto` and in-document link targets are kept; `javascript:`, `file:`, `data:` and the rest are dropped with a diagnostic. PDF JavaScript and actions are never converted.
- Parsing and output are bounded (`PdfHtmlOptions.Limits`, `MaxOutputBytesPerPage`, `MaxAssetsPerPage`, `MaxRasterPixels`).
- The same input and options give byte-identical output, at any degree of parallelism.

## Limits of this version

See [docs/architecture.md](docs/architecture.md) for what each part does today. In short: the semantic mode writes vector figures without a picture; the fixed-layout mode draws pages from their content as SVG and markup; the OCR package recognises text on scanned pages and pages with a garbled text layer in both modes (Latin, Greek and Cyrillic script).

## Build

```
dotnet build OnePdf.Html.slnx
dotnet test --solution OnePdf.Html.slnx
dotnet publish tests/OnePdf.Html.AotSmoke -r linux-x64   # NativeAOT check; use your own RID
dotnet publish tests/OnePdf.Html.Render.AotSmoke -r linux-x64
```

Set `ONEPDF_HTML_ARTIFACTS` to move build output out of the checkout.

Licensed under either of MIT or Apache-2.0 at your option. Copyright Recursive AI, LLC.
