#!/usr/bin/env bash
# Installs the released pdf2htmlEX binary for the comparison runs, under $1 (default ~/onepdf-html-eval/pdf2htmlex).
# pdf2htmlEX is used as a black box: this only downloads the published AppImage and checks its SHA-256. Nothing is installed system-wide.
# Prints the path to run. Version 0.18.8.rc1 (poppler 0.89.0), the Ubuntu focal build.
set -euo pipefail
dest="${1:-$HOME/onepdf-html-eval/pdf2htmlex}"
url="https://github.com/pdf2htmlEX/pdf2htmlEX/releases/download/v0.18.8.rc1/pdf2htmlEX-0.18.8.rc1-master-20200630-Ubuntu-focal-x86_64.AppImage"
sha="11de2583a3abce5f141fd7fafb1fea2c67b15886e546d6b7675c600012e6ab8c"
mkdir -p "$dest"
file="$dest/pdf2htmlEX.AppImage"
if [ ! -f "$file" ] || [ "$(sha256sum "$file" | cut -d' ' -f1)" != "$sha" ]; then
  curl -sSL -o "$file" "$url"
fi
echo "$sha  $file" | sha256sum -c - >&2
chmod +x "$file"
"$file" --version >&2
echo "$file"
