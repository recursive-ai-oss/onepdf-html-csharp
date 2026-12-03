#!/bin/bash
# Time per page and peak memory of both converters, one process per file, the first N pages of each file of the fixed set (N from the set).
# Usage: speed.sh <reps> [category]   (from the repository root)
# Environment: TOOL = the onepdf-html executable, P2H = the pdf2htmlEX executable (an extracted AppImage runs without FUSE), WORK = a scratch folder.
reps=${1:-3}
T=${TOOL:?path of the onepdf-html executable}
P=${P2H:?path of the pdf2htmlEX executable}
WORK=${WORK:?scratch folder}
out=$WORK/speed.csv
mkdir -p $WORK/run
echo 'category,file,pages,converter,rep,seconds,peak_kb,exit,html_files' > $out
tail -n +2 testdata/eval/fixed.csv | while IFS=, read cat file pages; do
  [ -n "$2" ] && [ "$cat" != "$2" ] && continue
  f=testdata/eval/files/$file
  [ -f "$f" ] || { echo "missing $f" >&2; continue; }
  for r in $(seq 1 $reps); do
    w=$WORK/run; rm -rf $w/*
    po="--pages 1-$pages"; pp="-f 1 -l $pages"; n=$pages
    [ "$pages" = all ] && { po=""; pp=""; n=$(grep -c . /dev/null); }
    /usr/bin/time -f '%e %M %x' -o $w/t1 $T $f -m fixed $po -o $w/o.html -q >/dev/null 2>&1
    [ "$pages" = all ] && n=$(grep -o '<section' $w/o.html | wc -l)
    echo "$cat,$file,$n,onepdf-html,$r,$(tr ' ' ',' < $w/t1 | tail -1),$(ls $w/*.html $w/*/*.html 2>/dev/null | wc -l)" >> $out
    rm -rf $w/*
    /usr/bin/time -f '%e %M %x' -o $w/t2 $P --dest-dir $w $pp $f >/dev/null 2>&1
    echo "$cat,$file,$n,pdf2htmlEX,$r,$(tr ' ' ',' < $w/t2 | tail -1),$(ls $w/*.html $w/*/*.html 2>/dev/null | wc -l)" >> $out
  done
done
