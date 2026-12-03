# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project follows [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- `Render`: header and footer templates may be HTML. A template with an image, a table, a link or an element with its own `class` or `style` is drawn as HTML in its margin box, carried by a CSS running element; `HtmlHeaderFooter.Html` is one such template across the whole page area (a logo with a title beside it, a two-column footer). Images in templates load through the same rules as the document's (the input's folder; the network only when enabled). A `date` placeholder shows `HtmlHeaderFooter.Date`, and nothing when the caller gives none. Scripts, event attributes and style elements in a template are dropped. Text-only templates work as before. The tool takes `--header-html <file>` and `--footer-html <file>`. Needs RecursiveAI.OneRender.Pdf 1.6.0.
- Semantic output: tables in untagged pages (ruled, unruled, partly ruled, spans, header rows and columns, continued over pages, right-to-left and CJK), also from recognised text; structure from tags or from layout (headings, nested lists, tables the tags describe, figures, captions, footnotes, form fields, annotations), de-hyphenated paragraphs, headers and footers marked, kept or dropped, and paragraphs, lists and tables joined across page breaks.
- `RecursiveAI.OnePdf.Html`: `PdfHtml.Convert` and the per-page `PdfHtmlConverter`, with semantic and fixed-layout output, page ranges, passwords, limits, cancellation, parallel pages written in order, output as one file or a file per page with images inline or as files, and diagnostics.
- `IPdfHtmlTextSource`, so a page's text can come from the PDF or from recognition.
- `RecursiveAI.OnePdf.Html.Ocr`: `OcrTextSource` recognises text with OneOcr for scanned pages and pages whose text layer is garbled or lies off the ink, in both modes, and hands over tables with their grid. `OcrMode` (never, auto, always), render resolution, pixel limit, languages, concurrency cap. Core gained `PdfHtmlTextSources.Assess` (the deterministic text-layer rules), `PdfHtmlPageText.Tables` and `PdfHtmlTextBlock.Kind`. The tool takes `--ocr auto|always|never` and `--ocr-lang`.
- `RecursiveAI.OnePdf.Html.Tool`: the `onepdf-html` command.
- `RecursiveAI.OnePdf.Html.Render`: HTML to PDF. `HtmlToPdf` (string, file, stream or URL in; bytes, stream or file out; batches in parallel) on `HtmlToPdfConverter` and `HtmlSource`. Options: page size, orientation and margins, header and footer templates with page number, total and title, link policy, an outline from the headings, metadata, tagging, PDF/UA-1 and PDF/A-2a. Files are read only below the input's folder; the network is off unless the input is a URL or `HtmlNetworkOptions.Enabled` is set, with `http`/`https`, size, count, time and redirect limits, and non-public addresses refused unless allowed. No script runs.
- `onepdf-html`: converts HTML (a file, a URL, standard input or several files) to PDF with flags for the options; the input is found among the arguments, so options and their values may come first.
