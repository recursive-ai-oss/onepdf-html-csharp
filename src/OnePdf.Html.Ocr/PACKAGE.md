# RecursiveAI.OnePdf.Html.Ocr

A text source for [RecursiveAI.OnePdf.Html](https://www.nuget.org/packages/RecursiveAI.OnePdf.Html) that recognises text on scanned PDF pages and on pages whose text layer is missing or broken, so both the semantic and the fixed-layout output have real, selectable text. Recognition is done by RecursiveAI.OneOcr; this package brings in its models, so the core package does not carry them.

```csharp
using OnePdf.Html;
using OnePdf.Html.Ocr;

using var ocr = new OcrTextSource(new OcrTextSourceOptions { Languages = ["en"] });   // or none: the engine decides per line
string html = PdfHtml.Convert("scan.pdf", new PdfHtmlOptions { TextSource = ocr });
```

`OcrMode.Auto` (the default) recognises a page only where its own text is missing (a scan), garbled (wrong character maps) or does not lie on the page's ink; a page with usable text is never recognised. `Always` and `Never` override that. This package brings the models for Latin, Greek and Cyrillic script. For Chinese, Japanese, Korean, Arabic, Persian, Urdu, Hebrew and the Indic languages, add `RecursiveAI.OneOcr.Models.Cjk`, `.Arabic`, `.Hebrew` or `.Indic` to your application: each puts its model in `oneocr-models/` beside it and the default engine uses it. `OcrTextSourceOptions.Languages` (BCP 47 tags) restricts recognition to the scripts named; a language whose model is not installed leaves its lines unread with an `ocr-language-unsupported` warning. One source is safe to share between threads, loads its models once, and bounds how many pages are recognised at once.

Words, lines and blocks come back in reading order with boxes, line direction, header and footer roles, block kinds and tables with their grid. Every recognised page carries an `ocr-page` diagnostic.

- Guide: https://github.com/recursive-ai-oss/onepdf-html-csharp/blob/main/docs/pdf-to-html.md#text-sources-and-ocr
- Source and documentation: https://github.com/recursive-ai-oss/onepdf-html-csharp
- Licensed under MIT or Apache-2.0. Third-party notices are in `THIRD-PARTY-NOTICES.md` in this package.
