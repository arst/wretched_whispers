#!/usr/bin/env bash
# Runs the live evals an area at a time, and tells an unlucky draw from a failure that repeats.
#
#   ./evals.sh items silver    those areas, and the smoke set that goes with every area
#   ./evals.sh full            every eval, and the harness's own tests
#   ./evals.sh areas           the areas, and how many evals each holds
#
# A change to one tool changes every request (all tools are offered every turn), so nothing replays from
# the response cache afterwards and a full run samples everything again: over an hour. Run the area the
# change touches while working, and the full run before a simulated run or after a change to a shared prompt.
#
# An eval that fails is run once more on fresh samples. Most evals allow a few misses out of several
# samples, so across seventy of them a full run usually has one that drew badly. Only "failed twice" fails
# the script. "Failed, then passed" is listed as well: an eval that keeps turning up there has a rate that
# moved, and the second draw would hide it.
#
# Needs the model credentials (see README.md); without them every live eval is skipped.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
PROJECT="$HERE/WretchedWhispers.Evals.csproj"
AREAS="$(grep -ohE '\[Area\(Area\.[A-Za-z]+' "$HERE"/*Evals.cs | sed 's/.*\.//' | sort | uniq -c)"

usage() { sed -n '2,6p' "$0" | sed 's/^# \{0,1\}//'; exit 2; }
[ $# -gt 0 ] || usage

filters=()
case "$1" in
    areas) echo "$AREAS"; exit 0 ;;
    full) [ $# -eq 1 ] || usage ;;
    *)
        for wanted in "$@"; do
            area="$(awk -v wanted="$wanted" 'tolower($2) == tolower(wanted) { print $2 }' <<<"$AREAS")"
            [ -n "$area" ] || { echo "No area '$wanted'. The areas:"; echo "$AREAS"; exit 2; }
            filters+=(--filter-trait "Area=$area")
        done
        filters+=(--filter-trait "Smoke=true")
        ;;
esac

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

dotnet build "$PROJECT" --nologo -v quiet -clp:NoSummary

# One line per eval as it finishes. --parallel none: the model's rate limit fails a turn outright.
run() { # <log> <dotnet test arguments>
    local log="$1"; shift
    dotnet test --project "$PROJECT" --no-build --parallel none --output Detailed "$@" 2>&1 | tee "$log" \
        | grep --line-buffered -aE '^(passed|failed|skipped) ' \
        | sed -uE 's/^([a-z]+) [A-Za-z0-9_.]*\.([A-Za-z0-9_]+).* \(([^()]*)\)$/  \1  \2 (\3)/' || true
}
count() { grep -aE "^ *$2: " "$1" | tail -1 | grep -oE '[0-9]+' || echo 0; }
failed_methods() { grep -aE '^failed ' "$1" | sed -E 's/^failed ([A-Za-z0-9_.]+).*/\1/; s/.*\.//' | sort -u; }
# What a failed eval said: the line after "from <assembly>".
reason() { awk -v name="$2" '$1 == "failed" && $2 ~ ("\\." name "(\\(|$)") { getline; getline; sub(/^ +/, ""); print substr($0, 1, 300); exit }' "$1"; }

run "$WORK/first.log" "${filters[@]}"

total="$(count "$WORK/first.log" total)"
[ "$total" -gt 0 ] || { echo "No tests ran:"; tail -5 "$WORK/first.log"; exit 2; }
mapfile -t failed < <(failed_methods "$WORK/first.log")

twice=()
if [ ${#failed[@]} -gt 0 ]; then
    echo "Running ${#failed[@]} failed on fresh samples..."
    retry=()
    for method in "${failed[@]}"; do retry+=(--filter-method "*.$method"); done
    WW_EVAL_RESULTS="$WORK/fresh" run "$WORK/retry.log" "${retry[@]}"
    mapfile -t twice < <(failed_methods "$WORK/retry.log")
fi

echo
echo "$(count "$WORK/first.log" succeeded) of $total passed, $(count "$WORK/first.log" skipped) skipped, in $((SECONDS / 60))m $((SECONDS % 60))s."
for method in "${failed[@]}"; do
    if printf '%s\n' "${twice[@]}" | grep -qx "$method"; then continue; fi
    echo "Failed, then passed on fresh samples: $method"
    echo "    $(reason "$WORK/first.log" "$method")"
done
for method in "${twice[@]}"; do
    echo "FAILED TWICE: $method"
    echo "    first: $(reason "$WORK/first.log" "$method")"
    echo "    again: $(reason "$WORK/retry.log" "$method")"
done
[ ${#twice[@]} -eq 0 ]
