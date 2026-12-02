#!/usr/bin/env python3
"""Fetches the local-only evaluation files listed in local.lock.csv (never committed; their terms do not allow redistribution).

    python3 fetch-local.py <cache directory>

Each file is checked against its pinned SHA-256. Writes <cache>/files/<name>.pdf and <cache>/fixed-local.csv, a set the fixed-layout
command reads: --set <cache>/fixed-local.csv. Safe to run again; files already present and matching are kept.
"""
import csv, hashlib, os, sys, urllib.request


def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        h.update(f.read())
    return h.hexdigest()


def main():
    cache = sys.argv[1]
    here = os.path.dirname(os.path.abspath(__file__))
    os.makedirs(os.path.join(cache, "files"), exist_ok=True)
    rows = list(csv.DictReader(open(os.path.join(here, "local.lock.csv"))))
    ok = []
    for r in rows:
        dest = os.path.join(cache, "files", r["name"] + ".pdf")
        if not (os.path.exists(dest) and sha(dest) == r["sha256"]):
            req = urllib.request.Request(r["url"], headers={"User-Agent": "onepdf-html-eval"})
            with urllib.request.urlopen(req, timeout=120) as resp, open(dest, "wb") as out:
                out.write(resp.read())
        if sha(dest) != r["sha256"]:
            print("SHA-256 mismatch, dropped:", r["name"])
            os.remove(dest)
            continue
        ok.append(r)
    with open(os.path.join(cache, "fixed-local.csv"), "w") as f:
        f.write("category,file,pages\n")
        for r in ok:
            f.write(f"{r['category']}-local,{r['name']}.pdf,{r['pages']}\n")
    print(len(ok), "of", len(rows), "files in", cache)


main()
