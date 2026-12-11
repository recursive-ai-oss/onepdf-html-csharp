# Comparison with pdf2htmlEX, and semantic accuracy

The headline numbers on the front page come from here. Back to the [README](../README.md).

[pdf2htmlEX](https://github.com/pdf2htmlEX/pdf2htmlEX) is a native command-line program that makes fixed-layout HTML; OnePdf.Html is a managed library (and tool) with two output modes and the reverse direction. The measured comparison is made with the harness in `tools/OnePdf.Html.Eval`, which runs both converters as external commands on the same pages: Chrome opens each converter's HTML, and the result is compared with the OneImage.Pdf render of the page (visual similarity), with the text OnePDF extracts (text equality), and by output size and conversion time.

## Fixed layout

Fixed layout, 100 pages of the 62 files in `testdata/eval/fixed.csv` (13 categories: text, multi-column, tables and math, forms, images, vector maps, transparency, Type 3, CJK, right-to-left, rotated, scans with a text layer, repaired broken files):

| Quality (harness session) | OnePdf.Html | pdf2htmlEX |
|---|---:|---:|
| Visual similarity to the page render (SSIM, mean of pages; higher is better) | 0.980 | 0.887 |
| Ink that differs from the render, % (lower is better) | 1.4 | 26.1 |
| Text content error, % against the page's text (lower is better) | 0.4 | 9.9 |
| Reading-order error, % (lower is better) | 0.7 | 18.5 |
| HTML per page, KiB (total bytes over total pages) | 41 | 147 |

| Speed (bench session) | OnePdf.Html | pdf2htmlEX |
|---|---:|---:|
| Conversion time, ms per page, median of the 62 files (mean in brackets) | 15 (30) | 80 (113) |
| Peak memory of one conversion, MiB, median of the files (largest) | 36 (137) | 32 (59) |

The memory row is not a win: pdf2htmlEX's resident set is a little smaller, because OnePdf.Html draws a page picture for anything a browser cannot express and holds it while the page is converted.

## Method
 Quality: `tools/OnePdf.Html.Eval fixed` on the set above, one full session shortly before the release candidate (the fixed-layout code differs from the release only by the picture-piece limit and the glyph-width and code-point guards listed in the changelog, which touch no page of the set except by the rows they are written for), on a Ryzen 9 7950X3D machine (Linux 7.0), Chrome 155.0.8059.84 headless, the NativeAOT `onepdf-html` tool, pdf2htmlEX 0.18.8.rc1 with its default flags (`--dest-dir`, no other options). Each page is rendered by Chrome from each converter's HTML and compared with the OneImage.Pdf render of the page at 96 dpi (SSIM and ink mismatch); the text is compared with OnePDF's extraction of the page. The quality session ran with other jobs on the machine, so its times are not published. Speed: one process per file, the pages the set lists (the whole file where it says all), converting from a file to a file, three repetitions, the median of the repetitions per file; wall time from `/usr/bin/time` and peak resident set (`%M`) of the process, run alone on the machine (a `bench` lease on a 16-core, 32-thread machine; load average 3 to 5 from the machine's idle services before, during and after). Process start-up is included in both, which favours a native tool. The speed rows come from `tools/OnePdf.Html.Eval/scripts/speed.sh` and `speed-summary.py`. One file (`raw-broken-truncated-tail.pdf`) gives pdf2htmlEX no output and is left out of its rows. Numbers from one machine and one session are indicative of the ratio, not of any other machine.

## Semantic output

Semantic output has no counterpart in pdf2htmlEX, so it is judged on its own: structure accuracy against tagged PDFs (tags hidden for the untagged run) and reading order against OnePDF's extraction.

Semantic results on the 54 files of `testdata/eval/semantic.csv` (generated documents with exact truth, and real producers' tagged files with the tags removed before conversion), 7,415 truth items; F1 % per kind, higher is better:

| Kind | Truth items | F1 |
|---|---:|---:|
| Heading (with level) | 171 | 74.8 |
| Paragraph | 836 | 80.8 |
| List | 72 | 66.2 |
| List item | 198 | 79.9 |
| Table | 97 | 85.9 |
| Table cell (position, spans, header) | 5,861 | 77.7 |
| Figure | 155 | 72.5 |
| Caption | 6 | 70.6 |
| Link | 17 | 97.1 |
| Note | 2 | 100.0 |
| All kinds | 7,415 | 77.9 |

The generated documents and the ruled, partly ruled, unruled, continued and beside-text table sets score 100.0; the real producers' files carry the loss (slides 69.5, tables 55.5, rotated pages 50.5). Reading order against the truth text (content error / order error, lower is better): 3.2 % / 4.4 % overall, 0.0 / 0.0 on the generated documents. Figure alt text is not recovered from untagged files (0 of 8). One session on the machine of the table above, with other jobs running (load 14 on a 16-core machine), so no time is published for it.
