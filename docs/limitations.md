# Limits of this version

- Text on a PDF page is converted as the PDF's text layer says. Without OCR, a scan stays a picture of text.
- OCR reads Latin, Greek and Cyrillic script, and Chinese, Japanese, Korean, Arabic, Persian, Urdu, Hebrew and nine Indic languages once the matching `RecursiveAI.OneOcr.Models.*` package is added ([measured](pdf-to-html.md#the-ocr-package): scanned CJK pages 0.4 % text error, Arabic and Hebrew 2.9 %). Other scripts, such as Thai, are left unread.
- In semantic output, a figure drawn with paths becomes a picture that includes any text inside its area (kept as hidden text for search and screen readers).
- Fixed layout does not simulate overprint, does not apply a shading pattern's graphics state, and draws a knockout group that holds transparent content from a page picture. Meshes and function shadings, some patterns and some masks also come from a page picture. Each case is a diagnostic.
- Table detection in untagged files is heuristic: it refuses charts, prose columns and line-number grids on purpose, and a ruled form can still be taken for a table.
- HTML to PDF follows what OneRender supports of CSS for print; the document's own `@page` rules apply unless you set the options.

See [diagnostics.md](diagnostics.md) for how each case is reported and [architecture.md](architecture.md) for how the converter is built.
