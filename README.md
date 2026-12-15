# OnePdf.Html

[Website](https://recursiveai.org/onepdf-html/) · [Docs](https://recursiveai.org/onepdf-html/docs/) · [Cookbook](https://recursiveai.org/onepdf-html/cookbook/)

**Turn a PDF into clean, reflowing HTML or an HTML page that looks exactly like it, and turn HTML back into an accessible PDF, from .NET code or the command line.** It is pure managed code: one `dotnet add package`, nothing native to install or ship, and it runs wherever .NET runs, NativeAOT included. Optional OCR reads scans.

[![NuGet](https://img.shields.io/nuget/v/RecursiveAI.OnePdf.Html)](https://www.nuget.org/packages/RecursiveAI.OnePdf.Html)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](#install)
[![License](https://img.shields.io/badge/license-MIT%20OR%20Apache--2.0-blue)](#license)

## Why OnePdf.Html

- **Two kinds of HTML from a PDF.** *Semantic* HTML is clean, reflowing markup in reading order (headings, paragraphs, lists, tables, figures, links, notes), built from the PDF's tags or inferred from its layout; use it to read, search and republish. *Fixed-layout* HTML looks like the page, with selectable text in the PDF's own glyph shapes over vector graphics ([modes](docs/pdf-to-html.md#choosing-a-mode)).
- **Close to the page, and small.** Against [pdf2htmlEX](https://github.com/pdf2htmlEX/pdf2htmlEX) on the same 100 pages, fixed layout scores 0.980 against 0.887 visual similarity and 0.4 % against 9.9 % text error, at 41 KiB of HTML per page against 147 and a median 15 ms per page against 80 (table below). Peak memory is not a win: 36 MiB median against 32.
- **The reverse direction too.** HTML to PDF takes a string, file, stream or URL and writes a tagged PDF with page size, margins, headers and footers, an outline, and PDF/UA-1 or PDF/A-2a ([guide](docs/html-to-pdf.md)).
- **Semantic accuracy, measured.** On 54 files and 7,415 truth items, structure scores 77.9 F1 overall (generated documents and the ruled and unruled table sets 100.0; real producers' files with their tags removed are the hard part, for example slides 69.5), and reading order has 3.2 % content and 4.4 % order error ([results](docs/comparison.md#semantic-output)).
- **Safe on files you did not write.** The HTML never contains script or a remote reference, all text goes through one escaping serialiser, parsing is bounded, and the same input gives byte-identical output ([details](docs/safety.md)).
- **Pure managed.** `net10.0`, NativeAOT- and trim-compatible (and no native libraries), built on [OnePDF](https://github.com/recursive-ai-oss/onepdf-csharp), [OneImage](https://github.com/recursive-ai-oss/oneimage-csharp), [OneHtml](https://github.com/recursive-ai-oss/onehtml-csharp) and [OneRender](https://github.com/recursive-ai-oss/onerender-csharp). The command line is a native executable on four platforms, so a short document converts in tens of milliseconds.

Fixed-layout output against pdf2htmlEX 0.18.8.rc1, run with its default flags on the same pages:

| Fixed layout, 100 pages of 62 files | OnePdf.Html | pdf2htmlEX |
|---|---:|---:|
| Visual similarity to the page render (SSIM, higher is better) | 0.980 | 0.887 |
| Text content error, % (lower is better) | 0.4 | 9.9 |
| HTML per page, KiB | 41 | 147 |
| Conversion time, ms per page, median | 15 | 80 |

[Method, the other rows, the memory loss and semantic accuracy →](docs/comparison.md)

## Install

Command line (a native executable for linux-x64, linux-arm64, osx-arm64 and win-x64, so a short document converts in tens of milliseconds; a framework-dependent build for every other platform):

```
dotnet tool install -g RecursiveAI.OnePdf.Html.Tool
```

Libraries:

```
dotnet add package RecursiveAI.OnePdf.Html          # PDF to HTML
dotnet add package RecursiveAI.OnePdf.Html.Ocr      # optional: recognise text on scanned pages (Latin, Greek, Cyrillic)
dotnet add package RecursiveAI.OneOcr.Models.Cjk    # optional: also Chinese, Japanese, Korean (.Arabic, .Hebrew, .Indic likewise)
dotnet add package RecursiveAI.OnePdf.Html.Render   # HTML to PDF
```

| Package | What it is | Pulls in |
|---|---|---|
| `RecursiveAI.OnePdf.Html` | The PDF to HTML converter. | OnePdf, OnePdf.Fonts, OneFont, OneImage, OneImage.Pdf, OneHtml |
| `RecursiveAI.OnePdf.Html.Ocr` | Recognises text on scanned pages and on pages with a broken text layer. | OnePdf.Html, OneOcr (and its models, which carry the model weights) |
| `RecursiveAI.OnePdf.Html.Render` | HTML to PDF. A separate package, so PDF to HTML users do not get a layout engine and its fonts. | OneRender.Pdf (OneRender, its image back end and OFL fonts), OneHtml |
| `RecursiveAI.OnePdf.Html.Tool` | The `onepdf-html` command, both directions. | The three packages above |

OnePDF, OneImage, OneHtml, OneRender, OneFont and OneOcr are this family's own pure-managed libraries; they are pulled in automatically.

All four share one version. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists what ships inside them.

## Quick start

PDF to HTML:

```csharp
using OnePdf.Html;

string html = PdfHtml.Convert("report.pdf");                                    // reflowing HTML, as text
PdfHtml.Convert("report.pdf", "fixed.html",                                     // fixed-layout pages, one file
    new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
PdfHtml.Convert("report.pdf", "pages",                                          // a file per page, images and fonts as files
    new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files,
                         PageRanges = PdfHtmlPageRanges.Parse("1-2") });
```

HTML to PDF:

```csharp
using OnePdf.Html.Render;

byte[] pdf = HtmlToPdf.ConvertFile("page.html");                                 // relative CSS, images and fonts load from the file's folder
HtmlToPdf.ConvertFile("page.html", "letter.pdf", new HtmlToPdfOptions
{
    PageSize = HtmlPageSize.Letter, Orientation = HtmlPageOrientation.Landscape, Margins = HtmlMargins.FromMillimeters(20),
    Header = new HtmlHeaderFooter { Left = "Quarterly report", Right = "<span class=\"title\"></span>" },
    Footer = HtmlHeaderFooter.PageXOfY(),                                          // "Page 3 of 12" on every page
    Profile = HtmlPdfProfile.PdfA2aAndUA1,                                          // PDF/A-2a and PDF/UA-1 in one file
});
```

On the command line, the direction follows the input:

```
onepdf-html report.pdf                                 # report.html beside the input (reflowing)
onepdf-html report.pdf --mode fixed -o fixed.html
onepdf-html scan.pdf --ocr auto                        # recognise text where a page has none
onepdf-html page.html -o page.pdf --page-numbers --profile ua1
```

## Where to go

- **PDF to HTML:** the [guide](docs/pdf-to-html.md) (every option, the semantic mapping, fixed-layout output, per-page conversion, output files and OCR).
- **HTML to PDF:** the [guide](docs/html-to-pdf.md) (inputs, page setup, headers and footers, PDF/UA and PDF/A, resources and the network, batches).
- **Command line:** the [reference](docs/cli.md).
- **Choosing a converter:** the [comparison with pdf2htmlEX](docs/comparison.md), with method and semantic accuracy.
- **Safety and limits:** [safe by construction](docs/safety.md), [limits of this version](docs/limitations.md), [diagnostics and bounds](docs/diagnostics.md).
- **For maintainers:** [building and testing](docs/building.md), [architecture](docs/architecture.md), [changelog](CHANGELOG.md).

Every code sample in the README and the guides is compiled and run by `tests/OnePdf.Html.Docs.Tests`.

## License

Licensed under either of [MIT](LICENSE-MIT) or [Apache-2.0](LICENSE-APACHE) at your option. Copyright Recursive AI, LLC.
