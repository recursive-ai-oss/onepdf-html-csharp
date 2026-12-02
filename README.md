# OnePdf.Html

Convert PDF files to HTML in .NET, in two modes: reflowing semantic HTML, or fixed-layout HTML that looks like the page. Pure managed code on [OnePDF](https://github.com/recursive-ai-oss/onepdf-csharp), [OneImage](https://github.com/recursive-ai-oss/oneimage-csharp) and [OneHtml](https://github.com/recursive-ai-oss/onehtml-csharp); `net10.0`, NativeAOT- and trim-compatible, no native code.

| Package | What it is |
|---|---|
| `RecursiveAI.OnePdf.Html` | The converter. |
| `RecursiveAI.OnePdf.Html.Ocr` | A text source that recognises text on scanned pages and pages with a broken text layer. |
| `RecursiveAI.OnePdf.Html.Tool` | The `onepdf-html` command-line tool (`dotnet tool install -g RecursiveAI.OnePdf.Html.Tool`). |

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

## The two modes

- **Semantic**: reflowing, accessible HTML in reading order. A tagged PDF's structure tree gives the structure (headings, lists, tables, figures with alt text, captions, notes); an untagged one gets headings from the outline and the type, de-hyphenated paragraphs, nested lists, footnotes linked both ways, figures, links, form fields and annotations. A paragraph or table a page break cuts is written once. Headers and footers can be marked, kept or dropped (`HeadersAndFooters`), page boundaries are markers or sections (`PageBoundaries`), form fields are text or controls (`FormFields`), right-to-left blocks carry `dir`, and the document title, language and metadata go in `head`.
- **Fixed layout**: each page is a box of the page's size with a picture of the page behind it and the page's text over it as transparent, positioned, selectable words, so selecting and copying gives the page's text. Pictures are PNG, inline or as files.

## Safe by construction

PDF files are untrusted input and HTML is executable in a browser, so the output is built to be inert:

- It never contains script, and never refers to a remote resource. Nothing is fetched.
- All text and attribute values are escaped by one serialiser (OneHtml's).
- Only `http`, `https`, `mailto` and in-document link targets are kept; `javascript:`, `file:`, `data:` and the rest are dropped with a diagnostic. PDF JavaScript and actions are never converted.
- Parsing and output are bounded (`PdfHtmlOptions.Limits`, `MaxOutputBytesPerPage`, `MaxAssetsPerPage`, `MaxRasterPixels`).
- The same input and options give byte-identical output, at any degree of parallelism.

## Limits of this version

See [docs/architecture.md](docs/architecture.md) for what each part does today. In short: the semantic mode does not yet detect tables in untagged files and writes vector figures without a picture; the fixed-layout mode draws the page as one picture, with no vector or font reproduction; the OCR package has no recognizer wired in yet.

## Build

```
dotnet build OnePdf.Html.slnx
dotnet test --solution OnePdf.Html.slnx
dotnet publish tests/OnePdf.Html.AotSmoke -r linux-x64   # NativeAOT check; use your own RID
```

Set `ONEPDF_HTML_ARTIFACTS` to move build output out of the checkout.

Licensed under either of MIT or Apache-2.0 at your option. Copyright Recursive AI, LLC.
