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

## Semantic output (`Semantic/`)

The reflowing mode builds a small model per page (`SPage` of `SNode`s and styled `SRun`s) and renders it afterwards, so what a page break cuts can be joined first.

- **Two phases.** `PageEmitter.Prepare` builds a page's model (pages of a window in parallel), `Join` moves what continues from the next page into the page before (a paragraph, a list, a table, a note; one that ends a page and goes on at the top of the next is written once), `Render` writes the DOM. A page whose content all moved up is empty, and the next page joins the last page that still has content. Output is the same at any degree of parallelism.
- **Tagged pages** (`TaggedBuilder`): when at least four fifths of a page's visible text belongs to marked content the structure tree gives the page, the tree is the structure: headings, paragraphs, lists (`Lbl` dropped, `LBody` kept), tables (`THead`/`TBody`/`TFoot`, `TH` scope, spans), figures with alt text, captions (next to a figure they go in its `figcaption`), notes (`Note` and `FENote`), formulas, quotes, code, links, `Span` language and `ActualText`; `/RoleMap` is followed and artifacts are dropped. A page the tree misses is built as an untagged page.
- **Untagged pages** (`UntaggedBuilder`): blocks come from OnePDF's extraction (columns, RTL, vertical text). Headings come from the outline (a line that is exactly an outline title stands alone), then from size and weight against the document's type facts (`TextStats`, a sample of at most 40 pages). Paragraph lines are joined, with line-end hyphens removed when the next line starts in lower case, and without spaces between CJK lines. Bullet and numbered lists nest by marker and indent and keep their start number. Small print at the foot of a page, led by a marker or set apart, becomes a note linked both ways. Pictures become figures (JPEG passed through, otherwise PNG) with a caption attached when one stands next to them. Form fields and annotations are written as text or real controls and as asides.
- **Headers and footers.** The text layer of one page cannot tell what repeats, so the document sample decides: text in the top or bottom 12 % of a page that repeats, with its digits masked, on at least two sampled pages and 40 % of them. `PdfHtmlOptions.HeadersAndFooters` marks them (`doc-pageheader` / `doc-pagefooter`, the default), keeps them in the flow or drops them.
- **Page boundaries.** A zero-size `doc-pagebreak` marker with the id `page-N` by default; `PdfHtmlPageBoundaries.Section` wraps each page.
- **Landmark.** The pages sit in one `main`.
- **Table hook.** `UntaggedBuilder.AddTableBlock` is the one place where a table detector for untagged pages plugs in: it receives the lines of a block OnePDF flagged as a table and today writes one paragraph per line. Tables the tags describe are already tables. A table that continues on the next page is joined when its tags say so; untagged continued tables belong with the detector.

## Output safety

- Every string that comes from a PDF reaches the output through OneHtml's serialiser (`HtmlBuilder`). No code writes markup built from document text.
- `LinkPolicy` is the only place a link target is accepted: `http`, `https` and `mailto`, with no control characters. Internal links become page anchors or page-file URLs from the sink, and only for pages in the conversion.
- Emitters write numbers through `CssFormat` and never put document text in a `style` value.
- No script, no remote reference. A page that fails (a damaged page, a limit) is written empty with an error diagnostic; it does not stop the document.

## Determinism

No emitter reads the clock, the culture or thread identity. Numbers are formatted by `CssFormat`. Asset names come from the page number and a counter. Diagnostics are ordered by page, and OnePDF's own by object number and offset.

## Known gaps in this version

- Semantic: untagged tables are written as rows of text until the table detector exists; figures made of vector graphics are written as empty figures (with their caption and alt text, but no picture); pictures the tree puts inside text are written as figures, not inline; fonts are only marked as serif, sans or mono (no web fonts yet); a page whose tree covers less than four fifths of its text is built as untagged, so text outside the tree stays.
- Fixed layout: the page picture is a single PNG, text is placed per word at its box with a generic font, rotated and vertical text is not turned, and the picture is not split into vector, image and text.
- The page picture is drawn by a bridge that parses the file again for each page.
- Page pictures are PNG only.
