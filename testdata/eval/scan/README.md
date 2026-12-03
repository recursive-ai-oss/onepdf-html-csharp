# Image-only and broken-text-layer set

Pages for the OCR text source. `scan.csv` lists them (script, language, kind, file, truth text, source).

- `scan-*.pdf`: page 1 of a document drawn at 200 dpi as a grey JPEG and written as a PDF of that picture alone: no text layer. Latin (the generated semantic documents and four others), Greek and Cyrillic (generated here), and Chinese, Japanese, Korean, Arabic and Hebrew pages that the recogniser cannot read yet.
- `broken-*.pdf`: the generated documents with every font's character map replaced: `scrambled` (letters), `private-use` (private-use code points) or `no-map` (no map at all). The page looks right and extracts as something else.
- `*.truth.txt`: the text of the source page as OnePDF extracts it, in logical order.

Rebuild and score with `tools/OnePdf.Html.Eval.Scan` (`make --eval testdata/eval`, then `score --eval testdata/eval`, `detect --files <dir>`); the structure score runs with `OnePdf.Html.Eval semantic --set testdata/eval/scan-semantic.csv`. Sources, licenses and SHA-256 are in `../MANIFEST.csv`.
