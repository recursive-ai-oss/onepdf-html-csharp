# Architecture

How the converter is put together and where each kind of work belongs. HTML to PDF lives in `OnePdf.Html.Render`, a separate package; everything below is PDF to HTML.

## Flow

```
PDF -> PdfHtmlConverter -> per page: PageAnalyzer -> PdfHtmlPageAnalysis -> emitter -> PdfHtmlPage -> IPdfHtmlSink
       (open, options,      size, text layer,       (shared by both        Semantic or   fragment,      single file,
        page selection)     text source, links      emitters)              FixedLayout   assets,        file per page,
                            after safety rules                                           diagnostics    or your own
```

`ConvertTo` converts a window of pages in parallel and hands them to the sink in page order, so memory depends on the degree of parallelism, not the page count. Output does not depend on the degree.

## Where things go (`src/OnePdf.Html`)

| Folder | Holds | Work that belongs here |
|---|---|---|
| root | `PdfHtml` (happy path), `PdfHtmlConverter` (per page, streaming), options, diagnostics, page ranges | API shape, coordination of pages, limits |
| `Analysis/` | `PageAnalyzer`, `PdfHtmlPageAnalysis`, `DocumentContext`, `PageGeometry`, `PageRasterizer` | Everything computed once per page and shared by both emitters: text, links, the display list (built on first use), page geometry, outline lookups. New facts about a page (tables, figures, footnotes, images from the display list) are added to the analysis, not to an emitter |
| `Text/` | `IPdfHtmlTextSource`, the page-text model (`PdfHtmlPageText` and below), the text-layer source | The text seam. A source returns blocks, lines and words with geometry; both emitters read only this model, so extracted and recognised text behave alike |
| `Semantic/` | `SemanticEmitter` | Reflowing output: structure (headings, paragraphs, lists, tables, figures, footnotes, headers and footers), de-hyphenation and line joins, accessible markup |
| `Fixed/` | `FixedLayoutEmitter` | Fixed-layout output: positioned text and fonts, vector graphics as SVG, images, raster fallback per element or page |
| `Output/` | `IPdfHtmlSink` and its implementations, `AssetStore`, `DocumentShellBuilder` | Where bytes go: single file, page files, asset files or data URIs, the document head and metadata |
| `Html/` | `HtmlBuilder`, `LinkPolicy`, `CssFormat` | Building markup through OneHtml and the output safety rules |

An emitter implements `PageEmitter.Emit(EmitContext)`: it reads the analysis, builds one page element with the `HtmlBuilder`, puts images through `context.Assets` and reports with `context.Report`. Emitters hold no per-page state, because one instance serves every thread. `SemanticEmitter` and `FixedLayoutEmitter` share nothing but the analysis, so they can be worked on independently.

`OnePdf.Html.Ocr` implements `IPdfHtmlTextSource`. `OnePdf.Html.Tool` is the `onepdf-html` command; its `IConversionCommand` list (`Cli.cs`) is where each direction plugs in.

## Output safety

- Every string that comes from a PDF reaches the output through OneHtml's serialiser (`HtmlBuilder`). No code writes markup built from document text.
- `LinkPolicy` is the only place a link target is accepted: `http`, `https` and `mailto`, with no control characters. Internal links become page anchors or page-file URLs from the sink, and only for pages in the conversion.
- Emitters write numbers through `CssFormat` and never put document text in a `style` value.
- No script, no remote reference. A page that fails (a damaged page, a limit) is written empty with an error diagnostic; it does not stop the document.

## Determinism

No emitter reads the clock, the culture or thread identity. Numbers are formatted by `CssFormat`. Asset names come from the page number and a counter. Diagnostics are ordered by page, and OnePDF's own by object number and offset.

## Known gaps in this version

- Semantic: tables are written as rows of text, there are no lists, images, figures or footnotes, and lines are joined with a space (no de-hyphenation).
- Fixed layout: vector content, text and images are drawn as markup in painting order; no page picture is used unless a diagnostic with code `raster-fallback` says which element and why. Elements that fall back (cropped from one render of the page, PNG, or JPEG for large pieces): mesh shadings (types 4 to 7: browsers have no mesh gradient, and tessellating into triangles leaves seams and per-pixel colour differences), function-based shadings, radial shadings whose inner circle is not extended, tiling patterns whose cells overlap, and image masks painted with a pattern. If a page's display list cannot be built, the whole page is a picture.
- Fixed layout, not shown: overprint (a browser composites by alpha and blend mode only; reported once per page as `overprint`), knockout groups (drawn as ordinary groups; `knockout-group`), a soft mask's backdrop colour and the pattern `ExtGState`. A soft mask's transfer function is written as an SVG filter on the mask content, so areas the mask does not paint at all keep the transfer of zero only approximately.
- Fixed layout: only images are shared between pages (written once per document); clip paths, patterns and gradients are repeated on each page. Large opaque non-JPEG images are written as PNG.
- Fixed-layout text (`Fixed/Text/`): the page's text is written once, as real text. Each line of the extraction is one absolutely positioned, transformed element holding spans of the extracted Unicode; the spans are set in WOFF2 fonts built (OneFont `FontBuilder`) from the glyph shapes the PDF draws, whose character map leads each character to its shape and each ligature or cluster to its glyph (`MapSequence`, GSUB `ccmp`/`rlig`). A character that leads to different shapes in one PDF font (Arabic forms, stylistic variants) gets a font of its own. A glyph the extraction has no text for is mapped to a private-use character in a span that is `aria-hidden` and `user-select:none`. Lines sit in one container that is not a stacking context, in reading order; the composer gives layers even and text odd `z-index` values so painting order comes from stacking. Text that must stay inside a soft mask, group, blend mode or non-rectangular clip is written in that frame instead, at its painting position. Text that is not drawn by the text itself (invisible, stroked, clipping, Type 3, pattern-filled) is transparent text in a font that carries only advances. Words that run against their line's direction (numbers in right-to-left text) are spans that set their own direction, so glyph order and copied text both stay logical. `PdfHtmlOptions.Fonts = CssFamilies` writes no font: words are set in CSS families chosen from the font name and each word is placed where the PDF has it.
- The page picture is drawn by a bridge that parses the file again for each page.
- Page pictures are PNG only.
