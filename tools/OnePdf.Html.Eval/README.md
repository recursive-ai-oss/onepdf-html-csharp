# OnePdf.Html.Eval

Measures PDF to HTML converters against the same yardstick, so every change can be judged with numbers and the release gate can run as one command per mode. Every converter, ours included, is an **external command**: the harness has no code dependency on the converter, it only runs it and looks at the files it wrote.

What it uses as the reference:

- the **picture** of each page: `RecursiveAI.OneImage.Pdf`'s render of the PDF (96 dpi by default);
- the **text** of each page: `RecursiveAI.OnePdf`'s extraction with default options;
- the **structure**: the PDF's own tags (read with `RecursiveAI.OnePdf`), or a document built in code with `RecursiveAI.OnePdf.Layout`, whose tree is exact by construction;
- the **browser**: one headless Chrome, driven over the DevTools protocol, opens every converter's HTML.

## Run it

```
dotnet build tools/OnePdf.Html.Eval -c Release -p:ArtifactsPath=<build output dir>
dotnet <build output dir>/bin/OnePdf.Html.Eval/release/OnePdf.Html.Eval.dll <command> ...
```

Needs a Chrome or Chromium (`--chrome <exe>` or the `CHROME` variable; `google-chrome` on the path is found). Long runs belong on a build machine.

### Fixed layout

```
OnePdf.Html.Eval fixed --set testdata/eval/fixed.csv \
    --converter <path to onepdf-html> \
    --pdf2htmlex <path to pdf2htmlEX> \
    --dropin acrobat=<folder> \
    --results <dir> --work <dir>
```

For each page of each file in the set (62 files, 100 pages, 13 categories: text, multi-column, CJK, right-to-left, vector and maps, images, transparency, Type 3, forms and annotations, scanned with an OCR layer, broken and repaired, rotated, tables and math), it:

1. cuts the pages out into a PDF of their own, so every converter is given the same small input;
2. renders them with the reference renderer and extracts their text;
3. runs each converter on that PDF (`--mode fixed`);
4. opens the HTML in Chrome, finds the page boxes, takes a screenshot of each box at the reference's pixel size;
5. scores it.

Metrics, per page, then aggregated per category and overall:

| metric | definition |
|---|---|
| **SSIM** | mean structural similarity of the luminance over 8x8 windows every 4 pixels (constants 6.5025 and 58.5225). 1 is identical. White paper counts, so scores sit high: compare converters with each other, not with 1. |
| **ink mismatch** | both pictures are averaged over 3x3 blocks, so exact anti-aliasing and sub-pixel shifts do not count. A block differs when a channel of its average differs by more than 48 of 255. The differing blocks are divided by the blocks that hold ink (average darker than 215) in either picture. 0 is identical. |
| **text content error** | the extraction scorer's content error: tokens sorted and joined, Levenshtein distance over the reference's length. Order-free. |
| **text order error** | token-sequence Levenshtein distance over the reference's token count. |
| **size** | bytes of every file the converter wrote, per page judged (KiB). |
| **time** | wall time of the converter process per page judged (ms). Indicative: run on a quiet machine for numbers worth quoting. |

The page's text is Chrome's `innerText` of the page box, as a reader would copy it. A page a converter does not produce, or a file it fails on, scores the worst case. The text reference is the extraction in logical order, so a converter that writes right-to-left text in visual order is penalised on those files by design.

The pages in the HTML are found with `--page-selector` (default: `[data-page-no], .pf, section.page, .page`); a one-page file with no match is judged by its `<body>`. The worst ten pages per converter are kept as `worst/<converter>/<ssim>-<file>-p<n>.png`: reference, converted and difference side by side.

Results: `fixed-results.md` (the tables, the machine, CPU, cores, load and Chrome version), `fixed-pages.csv`, `fixed-files.csv`.

### Semantic

```
OnePdf.Html.Eval semantic --set testdata/eval/semantic.csv \
    --converter <path to onepdf-html> [--pdf2htmlex ...] [--dropin name=<folder>] [--tagged]
```

The set has two kinds of truth:

- **generated**: eight documents built by `OnePdf.Layout` (headings, nested lists, tables with spans and header rows, a table over three pages, figures with alt text, columns, a footnote, links). The same description makes the PDF and the truth tree (`semantic/<name>.truth.json`), so the truth is exact. `gen` checks the tags the layout writer wrote against the construction.
- **real-tagged**: real producers' files whose structure tree is the truth (`tags` in the set file).

Each file is converted **without its tags** (they are removed first; `--tagged` gives the converter the tagged file instead), the HTML's DOM is read in Chrome and mapped to the same vocabulary as the truth, and both trees go through one extractor, so neither side is favoured.

| metric | definition |
|---|---|
| **structure F1** | per kind, items of the truth and of the output are aligned in document order; an item matches when its attributes are equal and its text is at least 80 % similar (white space is not compared). F1 = 2 x matches / (truth items + found items). Kinds: heading (level), paragraph, list (ordered, depth), list item (depth), table (rows, columns), cell (row, column, spans, header or data), figure (alt text), caption, link (target), note. |
| **reading order** | content and order error (as above) of the truth text against the HTML's text in document order. |

The mapping from HTML (see `HtmlMap.cs`): `h1`-`h6` (or `role=heading` with `aria-level`), `p`, `ul`/`ol` and `li`, `table` with `tr`/`th`/`td` (`colspan`, `rowspan`) and `caption`, `figure` or `img` (`alt`) with `figcaption`, `a[href]`, any element with `role="doc-footnote"` or `"doc-endnote"` as a note, and `role="doc-pageheader"` or `"doc-pagefooter"` as an artifact (page furniture, left out like the tags' artifacts). Everything else is a transparent container.

A figure is scored by presence and position (its place among the figures in document order) when the converter is given the PDF with its tags removed, because such a file carries no alt text to find; the row "Figure alt" reports separately how many of the figures that have alt text in the truth got the same text. With `--tagged` the alt text is part of the match. Every converter is scored the same way.

Before scoring, both trees are coalesced the same way: sibling captions with nothing between them become one caption (producers tag each line of a caption), and sibling links with nothing between them and the same target, or none, become one link (producers tag each fragment of an address). Running heads and feet marked with `doc-pageheader` / `doc-pagefooter` are artifacts, as the tags' own artifacts are. The items compared are written to `items/<file>.<converter>.truth.txt` and `.found.txt` in the results folder.

A real producer's tags often cover only part of a page (running heads, side text, captions it forgot). The truth is what the tags cover. A found heading, paragraph, list item, caption or note whose text shares fewer than half of its four-character runs with the truth's text is about text the truth says nothing on, so it is neither a hit nor an extra; the same rule applies to every converter and to both input modes. The results report that share (per category, and per file in `semantic-files.csv`: `uncovered_items`, `uncovered_chars`, `text_chars`). Content and order error are not filtered, so text outside the tags still counts there. A small picture inside a line of text (`img` in a paragraph, list item, cell, heading or span) is part of the line and not a figure in either tree.

Results: `semantic-results.md`, `semantic-files.csv`.

### Other converters

- **pdf2htmlEX**: `scripts/install-pdf2htmlex.sh [dir]` downloads the released AppImage (pinned version and SHA-256) and prints its path for `--pdf2htmlex`.
- **Anything else, with no code**: put its output in a folder as `<folder>/<file name>.html` (assets beside it) and pass `--dropin name=<folder>`; the file names are the PDF's, without extension.
- **Any command**: `--competitor "name=exe|args"`, where the args are split on spaces and `{in}` (the PDF), `{out}` (an empty directory), `{outfile}` (`{out}/<name>.html`) and `{mode}` are replaced.

### Local-only files

`testdata/eval/local.lock.csv` pins files that may not be redistributed (URL, SHA-256). `python3 testdata/eval/fetch-local.py <cache dir>` fetches and verifies them, and writes `<cache dir>/fixed-local.csv` for `--set`. They are never committed.

### Other commands

- `gen --out <dir>` writes the generated semantic documents, their truth, and checks the written tags against the construction. `--set rotated` writes the generated tables turned (page `/Rotate` 90, 180, 270) and drawn sideways on an upright page (`h-rot*`, `h-side*`, kept in `testdata/eval/heldout/`); `untag --set <folder> --out <folder>` copies PDFs with their tags removed, the input the semantic run gives a converter.
- `items --set <file.pdf|truth.json>` lists the structure items of a file's tags or a truth file.

## Test data

`testdata/eval/files/` holds unmodified copies of files from the PDF library's test data (generated by us, public-domain federal documents, CC BY papers and slide decks), listed with source, licence and SHA-256 in `testdata/eval/MANIFEST.csv`, which also lists the generated documents in `semantic/` and `heldout/`. `make-corpus.py <that testdata directory>` rebuilds the copies, fixed.csv and the rows for them in MANIFEST.csv; rows for our generated documents are kept.

## Time and memory per file

`scripts/speed.sh <reps> [category]` converts each file of the fixed set in its own process with both converters and records wall time and peak resident set (`/usr/bin/time`) to `$WORK/speed.csv`; `scripts/speed-summary.py <csv>` prints the medians. Set `TOOL` (the onepdf-html executable), `P2H` (the pdf2htmlEX executable) and `WORK` (a scratch folder), and run it alone on the machine for publishable numbers.
