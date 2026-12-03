# Third-party notices

OnePdf.Html is licensed `MIT OR Apache-2.0`, Copyright Recursive AI, LLC.

## What the packages contain

The four packages of this repository (`RecursiveAI.OnePdf.Html`, `.Ocr`, `.Render` and `.Tool`) contain this repository's own code and nothing else: no embedded data tables, fonts, model weights or other third-party files. What they bring in comes through their dependencies, which are separate packages that carry their own license files and notices in the package. An application that ships these packages ships those too; keep their notice files with it.

| Package | Depends on | Third-party material that dependency ships, and where its notice is |
|---|---|---|
| `RecursiveAI.OnePdf.Html` | `RecursiveAI.OnePdf` | Data derived from Adobe's Core 14 AFM files, the Adobe Glyph List and Adobe's `cmap-resources` (BSD-3-Clause), encoding tables, and the Unicode Character Database (Unicode License v3). Notices: `THIRD-PARTY-NOTICES.md` in that package. |
| | `RecursiveAI.OnePdf.Fonts` | Liberation Sans, Serif and Mono, Noto Sans Math and Noto Sans Symbols fonts under the SIL Open Font License 1.1, unmodified. Texts: `licenses/` in that package, with its `THIRD-PARTY-NOTICES.md`. |
| | `RecursiveAI.OneFont` | Tables generated from the Unicode Character Database (Unicode License v3). Notice: `THIRD-PARTY-NOTICES.md` in that package. |
| | `RecursiveAI.OneImage`, `RecursiveAI.OneImage.Pdf` | Code only, under `MIT OR Apache-2.0`. |
| | `RecursiveAI.OneHtml` | Generated tables from the WHATWG Encoding and HTML Standards, W3C CSS and WAI-ARIA data, and the IANA Language Subtag Registry. Notice: `THIRD-PARTY-NOTICES.md` in that package. |
| `RecursiveAI.OnePdf.Html.Ocr` | `RecursiveAI.OnePdf.Html` and `RecursiveAI.OneOcr` (which depends on `RecursiveAI.OneOcr.Models`) | The recogniser's model weights, and a table generated from the Unicode Character Database 17.0.0 (Unicode License v3). `RecursiveAI.OneOcr.Models` lists the training and evaluation data behind the shipped models and the fonts used to render synthetic training data, with their licenses, in its `THIRD-PARTY-NOTICES.md`. |
| `RecursiveAI.OnePdf.Html.Render` | `RecursiveAI.OneRender.Pdf`, which brings `RecursiveAI.OneRender`, `RecursiveAI.OneRender.Image`, `RecursiveAI.OneImage.Svg` and `RecursiveAI.OneRender.Fonts`; and `RecursiveAI.OneHtml` | `RecursiveAI.OneRender.Fonts` ships Liberation Sans, Serif and Mono, Carlito, Caladea and Noto Sans Symbols 2, unmodified, under the SIL Open Font License 1.1 (family, version and copyright lines in its `THIRD-PARTY-NOTICES.md`; texts in `licenses/`). The other packages list generated tables and reference data as above. |
| `RecursiveAI.OnePdf.Html.Tool` | The three packages above | All of the above. |

The notice files in those packages also list material that is used only to test them; none of it is distributed.

## Fonts in the HTML this converter writes

PDF to HTML writes fonts into its output, so the output carries font data that comes from the input document or from the substitute fonts above. The converter builds every font in the output anew from glyph outlines, as a WOFF2 file under the generated family name `Page` or `Text`; it does not copy a source font's tables, and no source font's name is used.

- **Fonts embedded in the input PDF.** The output contains the glyph shapes the page draws from them, as a subset. Whether a font's license allows that is a matter between the document's owner and the font's license; the converter does not read or enforce a font's embedding-permission flags. `PdfHtmlOptions.Fonts = PdfHtmlFontMode.CssFamilies` writes no font at all and uses the reader's own fonts.
- **Fonts the PDF does not embed** (the standard 14 and other non-embedded fonts). The output contains subsets of the glyph outlines of the substitute fonts in `RecursiveAI.OnePdf.Fonts` (Liberation, Noto Sans Math, Noto Sans Symbols), which stay under the SIL Open Font License 1.1 (<https://openfontlicense.org>); the license text is in that package. The Reserved Font Names (Liberation, Arimo, Tinos, Cousine) are not used in the output. Each such web font carries the source font's copyright line (`name` ID 0), the SIL Open Font License 1.1 notice (ID 13) and the license URL <https://openfontlicense.org> (ID 14) in its `name` table, in fixed-layout and reflowing output alike, inline or as files. The converter asks for these fonts before any font installed on the machine, so the fonts in the output do not depend on the machine.

## Test and measurement material

This repository's own test files under `testdata/` are listed with their sources and licenses in `testdata/MANIFEST.csv`; they are not part of any package. Measurement tools under `tools/` run other converters as external commands for comparison and are not distributed.
