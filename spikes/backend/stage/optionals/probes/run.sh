#!/bin/sh
# From the repository root after a build: runs each probe through the lowered path and compares what it prints with expected.out, which the existing path printed.
for probe in "$(dirname "$0")"/*/; do
    name=$(basename "$probe")
    report=$(mktemp)
    MIST_SPIKE_LOWERED_BODIES=1 MIST_SPIKE_LOWERED_REPORT="$report" dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run "$probe" --quiet 2>&1 | cmp -s - "$probe/expected.out" \
        && result=same || result=DIFFERS
    echo "$name: output $result, lowered $(grep -v '^Standard' "$report" | awk -F'\t' '$6=="lowered"' | wc -l | tr -d ' ') of $(grep -vc '^Standard' "$report") bodies"
    rm -f "$report"
done
