#!/usr/bin/env bash
# Build, instrument and run one fuzz target under libFuzzer, or run it without libFuzzer.
#
#   fuzz/run.sh <target> <seconds> [seed dir] [extra libFuzzer flags...]   libFuzzer with coverage feedback
#   fuzz/run.sh mutate <target> <seconds>                                  in-process random mutation of the seeds, no coverage (smoke)
#   fuzz/run.sh replay <target> <file>...                                  run saved inputs once (reproduce a finding)
#
# Targets: semantic fixed ocr template html cli (see fuzz/README.md).
#
# Environment (nothing is baked into the script):
#   ONEPDF_FUZZ_WORK    required: where builds, corpora and findings go. Keep it outside the checkout.
#   ONEPDF_FUZZ_TOOLS   directory holding `fuzz/libfuzzer-dotnet` (the libFuzzer host) and `sharpfuzz/sharpfuzz` (the instrumenter).
#                       LIBFUZZER_DOTNET and SHARPFUZZ override the two paths. Not needed for mutate and replay.
#   ONEPDF_HTML_ARTIFACTS  build output root, as for every other project in the repo
#   DOTNET              the dotnet executable (default: dotnet from PATH)
#   FUZZ_TIMEOUT        per-input timeout in seconds (default 10)
#   FUZZ_RSS_MB         memory limit in MB (default 2048)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet_bin="${DOTNET:-dotnet}"
work="${ONEPDF_FUZZ_WORK:?set ONEPDF_FUZZ_WORK to a scratch directory outside the checkout}"
mkdir -p "$work"
case "$(readlink -f "$work")/" in
  "$root"/*) echo "ONEPDF_FUZZ_WORK must be outside the checkout" >&2; exit 2 ;;
esac
tools="${ONEPDF_FUZZ_TOOLS:-}"
host="${LIBFUZZER_DOTNET:-$tools/fuzz/libfuzzer-dotnet}"
instrument="${SHARPFUZZ:-$tools/sharpfuzz/sharpfuzz}"
export ONEPDF_HTML_ROOT="$root"

mode=fuzz
case "${1:-}" in
  replay) mode=replay; shift ;;
  mutate) mode=mutate; shift ;;
esac
target="${1:?usage: run.sh [replay|mutate] <target> <seconds> | <files>}"
shift

# Longest input per target.
case "$target" in
  semantic|fixed) maxlen=131072 ;;
  ocr) maxlen=4096 ;;
  template) maxlen=8192 ;;
  html) maxlen=16384 ;;
  cli) maxlen=512 ;;
  *) echo "unknown target '$target'" >&2; exit 2 ;;
esac

# The assemblies each target exercises; only these are instrumented (the harness itself needs no coverage).
case "$target" in
  semantic|fixed) libs=(OnePdf.dll OnePdf.Html.dll) ;;
  ocr) libs=(OnePdf.dll OnePdf.Html.dll OnePdf.Html.Ocr.dll) ;;
  template|html) libs=(OnePdf.Html.Render.dll RecursiveAI.OneHtml.dll) ;;
  cli) libs=(OnePdf.dll OnePdf.Html.dll OnePdf.Html.Render.dll onepdf-html.dll) ;;
esac

bin="$work/bin"
rm -rf "$bin"
mkdir -p "$bin"
"$dotnet_bin" build "$root/fuzz/OnePdf.Html.Fuzz/OnePdf.Html.Fuzz.csproj" -c Release -v quiet -clp:NoSummary -o "$bin"
dll="$bin/OnePdf.Html.Fuzz.dll"

corpus="$work/corpus/$target"
findings="$work/findings/$target"
mkdir -p "$corpus" "$findings"

if [[ "$mode" == replay ]]; then
  "$dotnet_bin" "$dll" replay "$target" "$@"
  exit $?
fi

seconds="${1:?usage: run.sh <target> <seconds> [seed dir]}"
shift
extra=""
if [[ $# -gt 0 && "${1:0:1}" != "-" ]]; then
  extra="$1"
  shift
fi

# Seeds come from the uninstrumented build. PDF seeds: the committed files under testdata/, plus the extra directory when one is given.
"$dotnet_bin" "$dll" seeds "$target" "$corpus" ${extra:+"$extra"} >/dev/null

if [[ "$mode" == mutate ]]; then
  ONEPDF_FUZZ_WORK="$work" "$dotnet_bin" "$dll" mutate "$target" "$seconds" "$corpus"
  exit $?
fi

[[ -x "$host" ]] || { echo "libFuzzer host not found at '$host' (set ONEPDF_FUZZ_TOOLS)" >&2; exit 2; }
[[ -x "$instrument" ]] || { echo "sharpfuzz not found at '$instrument' (set ONEPDF_FUZZ_TOOLS)" >&2; exit 2; }
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v "$dotnet_bin")")")}"
for lib in "${libs[@]}"; do
  [[ -f "$bin/$lib" ]] && "$instrument" "$bin/$lib" >/dev/null
done

# -max_total_time bounds the run; crashes, hangs and out-of-memory inputs are written to the findings folder.
ONEPDF_FUZZ_TARGET="$target" ONEPDF_FUZZ_WORK="$work" "$host" \
  --target_path="$(command -v "$dotnet_bin")" --target_arg="$dll" \
  -max_total_time="$seconds" -timeout="${FUZZ_TIMEOUT:-10}" -rss_limit_mb="${FUZZ_RSS_MB:-2048}" \
  -max_len="$maxlen" -artifact_prefix="$findings/" -print_final_stats=1 "$@" "$corpus"
