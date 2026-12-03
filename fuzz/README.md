# Fuzzing and the corpus sweep

Everything that reads untrusted input has a fuzz target, and a sweep tool converts a whole corpus and records outcome, time and peak memory per file. Nothing here is packed or shipped.

| Path | What |
|---|---|
| `fuzz/OnePdf.Html.Fuzz` | the fuzz targets (SharpFuzz under libFuzzer, plus local `mutate` and `replay` modes) |
| `fuzz/Shared/OutputSafety.cs` | the output-safety check, compiled into the fuzz project, the sweep tool and both test projects |
| `fuzz/run.sh` | builds, instruments and runs one target |
| `tools/OnePdf.Html.Sweep` | converts every PDF of a corpus in both modes, one process per file and mode, and writes a CSV |

## The output-safety check

`OutputSafety.Check(html)` parses the HTML the way a browser does and returns the violations. For the converters' output it requires:

- no `script`, `iframe`, `frame`, `frameset`, `object`, `embed`, `applet`, `base`, `template`, refreshing `meta`, SVG `foreignObject`, `set` or `animate*`;
- no event-handler attribute (`on…`) and no `srcdoc`;
- link targets (`a`, `area`) that are fragments, relative references, `http`, `https` or `mailto`, never `javascript:`, `data:`, `file:`, `vbscript:` or another scheme (tabs, newlines and case tricks inside the scheme are seen through);
- resource references (`src`, `srcset`, `poster`, `link href`, SVG `href`, CSS `url()`) that are fragments, relative paths or `data:` images and fonts, never an absolute or protocol-relative address;
- no CSS `@import`, `expression()`, `behavior` or `-moz-binding`, with CSS escapes decoded first;
- a well-formed document: the parser records no error, and the text holds none of the characters listed next.

The text rules (control characters other than tab, line feed and carriage return, DEL and the C1 controls, noncharacters, unpaired surrogates) are part of the default check. Browsers repair such characters, so they are no injection risk, but the converters replace them with U+FFFD when they write (`HtmlBuilder.Clean`) and the check holds them to it. `OutputChecks.Output & ~OutputChecks.Characters` turns them off, and the sweep does so with `--lenient-characters`. `OutputChecks.Markup` alone (no URL, CSS or well-formedness rules) is the contract of the header and footer template sanitiser, whose links and images are judged later by the link and resource policies.

## Targets

| Target | Input | What it checks |
|---|---|---|
| `semantic`, `fixed` | byte 0: option flags, byte 1: API choice, the rest a PDF | the whole conversion in each mode: joined text or page by page through a sink, one page or all, inline or file assets, header/footer handling, form fields, page boundaries. Only the typed errors may leave (`PdfException`, `PdfHtmlLimitException`, `ArgumentException`, cancellation); output passes the safety check; file asset paths stay under the sink's prefix. Limits are tightened (32 MiB streams, 16 M pixels, 32 MiB of HTML per page) |
| `ocr` | byte 0 selects: language tags and options of the OCR source, or a stand-in recogniser | the recogniser the input describes (blocks, lines, words, boxes, roles, tables, hostile text and extreme boxes) feeds the emitters of a fixed PDF; output passes the check. The language-tag parser and option validation run on arbitrary tags |
| `template` | a header or footer template | the sanitiser: its output holds no script, embedding, handler or animation element, whatever went in |
| `html` | flags, then NUL-separated: document, header template, footer template, slot text | HTML to PDF with the options this layer adds (header and footer in HTML or slot form, link policy, outline, tagging) on a document in an empty folder, network off. The result is a PDF that opens, carries no JavaScript, and holds only the links the policy allows |
| `cli` | bytes become arguments (a byte from `0xC0` picks an option from the tool's vocabulary, `0` separates arguments) and standard input | the command line in a sandbox folder: path separators are removed from arguments, so nothing outside the folder is read or written, and options that reach the network are never passed. Every input must end in an exit code of 0, 1, 2, 3 or 130 |

Seeds are written by `run.sh` from the committed corpora (`testdata/generated`, `repros`, `smoke`, `eval/*`, up to 300 PDFs of at most 96 KiB), from small hand-made inputs for the other targets, and from an extra read-only directory given as the third argument (for example `.../onepdf-csharp/testdata`, read in place, never copied).

## Running

```
export ONEPDF_FUZZ_TOOLS=/path/to/tools     # holds fuzz/libfuzzer-dotnet and sharpfuzz/sharpfuzz
export ONEPDF_FUZZ_WORK=/path/to/workdir    # builds, corpora, findings; must be outside the checkout

fuzz/run.sh semantic 600                     # libFuzzer for 10 minutes
fuzz/run.sh fixed 600 /path/to/more/pdfs     # with an extra directory of seeds
fuzz/run.sh mutate cli 60                    # no libFuzzer host: random mutation of the seeds in process, no coverage (a smoke run)
fuzz/run.sh replay semantic crash-file...    # run saved inputs once and print any exception
```

`run.sh` builds in Release into `$ONEPDF_FUZZ_WORK/bin`, instruments the library assemblies the target exercises, and runs libFuzzer with a 10 s per-input timeout (`FUZZ_TIMEOUT`) and a 2048 MB memory limit (`FUZZ_RSS_MB`). Findings land in `$ONEPDF_FUZZ_WORK/findings/<target>/`. Run one fuzz process at a time. The tools are the libFuzzer host from the SharpFuzz project (`libfuzzer-dotnet`, compiled with `clang++ -fsanitize=fuzzer`) and `dotnet tool install SharpFuzz.CommandLine --tool-path <dir>/sharpfuzz`.

A finding is fixed in the converter, minimised, and committed under `testdata/repros/` with a test that runs it.

### Gate commands

Each target for 600 s, one after another, on a node (`class: heavy`, 4 cores), in chunks of at most 30 minutes per lease:

```
for t in semantic fixed ocr template html cli; do fuzz/run.sh $t 600 "$PDF_SEEDS"; done
```

with `PDF_SEEDS` set to a read-only folder of extra PDFs (onepdf-csharp's `testdata` and a sample of the local corpora); leave the argument out for the committed seeds only. The result is clean when no file appears in `findings/` and the final stats show no crash, timeout or out-of-memory.

## Corpus sweep

```
dotnet build tools/OnePdf.Html.Sweep -c Release -o $WORK/sweep
dotnet $WORK/sweep/OnePdf.Html.Sweep.dll --dir testdata --out $WORK/committed.csv --jobs 4
dotnet $WORK/sweep/OnePdf.Html.Sweep.dll --dir $CACHE/files --dir $CORPUS/govdocs1 --out $WORK/local.csv --jobs 4
```

Options: `--modes semantic,fixed` (both by default), `--jobs n` conversions at a time, `--page-seconds 10`, `--file-seconds 300`, `--peak-mb 1024`, `--limit n`, `--skip n` (to run a big corpus in chunks), `--lenient-characters` (do not hold the text to the character rules).

Every file is converted in each mode in its own process, page by page, with the library's default limits and one conversion thread. Rows (`sha256` is the hash of the whole output, for comparing two runs): `file,mode,outcome,detail,pages,seconds,max_page_seconds,peak_mb,html_bytes,diagnostics,violations,sha256`. Outcomes:

- `ok`;
- `typed:<exception>`, a documented error for a file that cannot be converted (not a PDF, needs a password, over a limit); expected and counted;
- `crash:<exception>`, any other exception or a process that died;
- `violation`, the output failed the safety check (the violations are in the last column);
- `hang`, a page over `--page-seconds` or a file that has not finished after `--file-seconds` (the process is killed);
- `memory`, peak working set over `--peak-mb` (1 GiB, the same bar as OnePDF).

The exit code is 1 when any row is `crash`, `violation`, `hang` or `memory`, and each such row is printed again at the end as `FINDING`. With `--jobs` above 1 the times include contention; the gate run states its job count.

Local-only corpora are fetched by their own scripts and never committed: `python3 testdata/eval/fetch-local.py <cache dir>` (pinned URLs and SHA-256; writes `<cache dir>/files/`), and onepdf-csharp's `tools/corpus/fetch_local_corpus.py` for its GovDocs1 and SafeDocs samples (its crash and hang set).
