# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project follows [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Semantic output: structure from tags or from layout (headings, nested lists, tables the tags describe, figures, captions, footnotes, form fields, annotations), de-hyphenated paragraphs, headers and footers marked, kept or dropped, and paragraphs, lists and tables joined across page breaks.
- `RecursiveAI.OnePdf.Html`: `PdfHtml.Convert` and the per-page `PdfHtmlConverter`, with semantic and fixed-layout output, page ranges, passwords, limits, cancellation, parallel pages written in order, output as one file or a file per page with images inline or as files, and diagnostics.
- `IPdfHtmlTextSource`, so a page's text can come from the PDF or from recognition.
- `RecursiveAI.OnePdf.Html.Ocr`: `OcrTextSource` (no recognizer wired in yet).
- `RecursiveAI.OnePdf.Html.Tool`: the `onepdf-html` command.
