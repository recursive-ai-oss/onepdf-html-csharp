#!/usr/bin/env python3
"""Copies the evaluation files out of a checkout of the PDF library's test data, writes fixed.csv and MANIFEST.csv.

    python3 make-corpus.py <path to the library's testdata directory>

The files are unmodified copies. MANIFEST.csv says where each came from, under what terms, and its SHA-256: rows of the
library's own manifest are carried over, and our own generated documents are marked as such.
"""
import csv, hashlib, os, shutil, sys

# category -> [(path under testdata, pages)]; pages is a count of leading pages, "all", or "from-to".
SET = {
    "text": [("generated/pdf/chrome-single-column-en.pdf", "2"), ("generated/pdf/chrome-styles.pdf", "2"), ("generated/pdf/tex-article.pdf", "2"),
             ("generated/pdf/lo-report.pdf", "2"), ("realworld/pdf/report-02-gov840034.pdf", "2"), ("realworld/pdf/report-10-gov378915.pdf", "2"),
             ("realworld/pdf/old-02-gov714612.pdf", "2"), ("realworld/pdf/old-09-gov672225.pdf", "2"), ("generated/pdf/chrome-ligatures.pdf", "1")],
    "multi-column": [("generated/pdf/chrome-three-column-en.pdf", "2"), ("generated/pdf/lo-two-columns.pdf", "2"),
                     ("realworld/pdf/multi-column-08-gov252070.pdf", "2"), ("realworld/pdf/multi-column-06-gov714841.pdf", "2")],
    "cjk": [("realworld/pdf/cjk-07-zen18635107.pdf", "2"), ("realworld/pdf/cjk-03-zen17338282.pdf", "2"), ("generated/pdf/chrome-cjk-ja.pdf", "1"),
            ("generated/pdf/chrome-cjk-ja-vertical.pdf", "1"), ("generated/pdf/chrome-cjk-ko.pdf", "1")],
    "rtl": [("realworld/pdf/rtl-06-zen21756935.pdf", "2"), ("realworld/pdf/rtl-02-zen19402563.pdf", "2"), ("generated/pdf/chrome-rtl-arabic.pdf", "1"),
            ("generated/pdf/chrome-bidi-mixed.pdf", "1"), ("generated/pdf/chrome-rtl-hebrew.pdf", "1")],
    "vector-maps": [("govdocs/000162.pdf", "2"), ("govdocs/210477.pdf", "1"), ("generated/pdf/raw-shading-axial-radial.pdf", "2"),
                    ("generated/pdf/raw-shading-mesh.pdf", "2"), ("generated/pdf/raw-pattern-tiling.pdf", "1")],
    "images": [("realworld/pdf/slides-04-zen20747815.pdf", "2"), ("realworld/pdf/slides-02-zen3968879.pdf", "2"), ("govdocs/084532.pdf", "2"),
               ("pdf20examples/PDF 2.0 image with BPC.pdf", "1")],
    "transparency": [("generated/pdf/raw-knockout-paint.pdf", "1"), ("generated/pdf/raw-knockout-tk.pdf", "1"), ("pdf20examples/PDF 2.0 with page level output intent.pdf", "1")],
    "type3": [("generated/pdf/raw-type3.pdf", "1"), ("generated/pdf/chrome-emoji.pdf", "1")],
    "forms-annotations": [("realworld/pdf/form-01-gov336501.pdf", "2"), ("realworld/pdf/form-02-gov924174.pdf", "2"), ("generated/pdf/lo-form-fields.pdf", "1"),
                          ("generated/pdf/raw-appearance-widgets.pdf", "1"), ("generated/pdf/raw-annotations.pdf", "1"), ("generated/pdf/chrome-links-outline.pdf", "2")],
    "scanned-ocr": [("realworld/pdf/scanned-ocr-01-gov000236.pdf", "2"), ("realworld/pdf/scanned-ocr-10-gov252693.pdf", "2"),
                    ("repros/skew-ocr-layer.pdf", "1"), ("repros/scan-skew-plus3-one-column.pdf", "1")],
    "broken-repaired": [("generated/pdf/raw-broken-bad-xref-offsets.pdf", "all"), ("generated/pdf/raw-broken-no-xref-table.pdf", "all"),
                        ("generated/pdf/raw-broken-truncated-tail.pdf", "all"), ("generated/pdf/raw-broken-wrong-length.pdf", "all"),
                        ("repros/page-tree-w9-damaged.pdf", "2")],
    "rotated": [("realworld/pdf/rotated-07-gov504422.pdf", "2"), ("realworld/pdf/rotated-11-gov924787.pdf", "2"), ("generated/pdf/chrome-rotated-text.pdf", "1"),
                ("generated/pdf/raw-rotated-pages.pdf", "2"), ("generated/pdf/raw-base-rotated-90.pdf", "1")],
    "tables-math": [("realworld/pdf/table-09-gov588188.pdf", "2"), ("realworld/pdf/table-01-gov672231.pdf", "2"), ("generated/pdf/chrome-table-en.pdf", "2"),
                    ("realworld/pdf/math-06-zen6996901.pdf", "2"), ("realworld/pdf/math-02-zen20769000.pdf", "2")],
}

# Semantic set: real files with a structure tree whose tags are the truth (read when the set is run). Right-to-left files are left out:
# their tags give the text in storage (visual) order, so they are no truth for reading order.
TAGGED = [("realworld/pdf/slides-04-zen20747815.pdf", "slides"), ("realworld/pdf/slides-08-zen21418431.pdf", "slides"), ("realworld/pdf/cjk-05-zen20105292.pdf", "cjk"),
          ("realworld/pdf/multi-column-04-gov126858.pdf", "multi-column"), ("realworld/pdf/multi-column-10-gov630581.pdf", "multi-column"),
          ("realworld/pdf/math-07-zen19115493.pdf", "math"), ("realworld/pdf/table-08-gov294935.pdf", "tables"), ("realworld/pdf/rotated-04-gov084745.pdf", "rotated"),
          ("realworld/pdf/report-01-gov000331.pdf", "report"), ("generated/pdf/chrome-table-en.pdf", "tables"), ("generated/pdf/chrome-links-outline.pdf", "links"),
          ("generated/pdf/chrome-two-column-en.pdf", "multi-column"), ("generated/pdf/lo-report-tagged.pdf", "report"),
          ("realworld/pdf/cjk-01-zen14166681.pdf", "cjk"), ("realworld/pdf/cjk-06-zen7335909.pdf", "cjk"), ("realworld/pdf/cjk-09-zen19615417.pdf", "cjk"),
          ("realworld/pdf/rotated-03-gov084449.pdf", "rotated"), ("realworld/pdf/slides-09-zen3909475.pdf", "slides"), ("realworld/pdf/table-06-gov126409.pdf", "tables")]


def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def main():
    src = sys.argv[1]
    here = os.path.dirname(os.path.abspath(__file__))
    files = os.path.join(here, "files")
    os.makedirs(files, exist_ok=True)
    upstream = {}
    with open(os.path.join(src, "MANIFEST.csv"), newline="") as f:
        for row in csv.DictReader(f):
            upstream[row["path"]] = row
    chosen = {}
    for cat, entries in SET.items():
        for rel, _ in entries:
            chosen[rel] = True
    for rel, _ in TAGGED:
        chosen[rel] = True
    out_rows = []
    for rel in sorted(chosen):
        name = os.path.basename(rel).replace(" ", "-")
        shutil.copyfile(os.path.join(src, rel), os.path.join(files, name))
        up = upstream.get("testdata/" + rel)
        if up:
            out_rows.append([f"files/{name}", up["source_url"], up["upstream_ref"], up["license"], sha(os.path.join(files, name)), up["attribution"]])
        elif rel.startswith("generated/"):
            out_rows.append([f"files/{name}", "", "generated test document", "MIT OR Apache-2.0", sha(os.path.join(files, name)), "Recursive AI, LLC; fonts embedded under their own licences allowing embedding"])
        elif rel.startswith("pdf20examples/"):
            out_rows.append([f"files/{name}", "https://github.com/pdf-association/pdf20examples", "PDF Association PDF 2.0 examples", "CC-BY-SA-4.0", sha(os.path.join(files, name)), "PDF Association; unmodified"])
        else:
            raise SystemExit("no licence row for " + rel)
    # Rows for the documents we generate (semantic/, heldout/, refusals/, scan/, constructs/) are not made here; carry them over.
    kept = []
    manifest = os.path.join(here, "MANIFEST.csv")
    if os.path.exists(manifest):
        with open(manifest, newline="") as f:
            kept = [r for r in csv.reader(f) if r and r[0] != "path" and not r[0].startswith("files/")]
    out_rows.extend(sorted(kept))
    with open(manifest, "w", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["path", "source_url", "upstream_ref", "license", "sha256", "attribution"])
        w.writerows(out_rows)
    with open(os.path.join(here, "fixed.csv"), "w") as f:
        f.write("category,file,pages\n")
        for cat, entries in SET.items():
            for rel, pages in entries:
                f.write(f"{cat},{os.path.basename(rel).replace(' ', '-')},{pages}\n")
    # semantic.csv, heldout.csv and the other sets are kept by hand (they name categories and truth files); this script does not touch them.
    print(len(out_rows), "files copied")


main()
