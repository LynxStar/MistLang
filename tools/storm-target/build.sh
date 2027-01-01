#!/bin/bash
# Builds the Mist-target Storm output for Source/Mist/Grammar: tools/storm-target/build.sh <folder>
# MIST_CLI names the compiler's mist.dll; the default is this checkout's Debug build.
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
tool="$repo/tools/storm-target"
if [ $# -ne 1 ]; then
    printf 'usage: %s <folder>\n' "$0" >&2
    exit 2
fi

mkdir -p "$1"
folder="$(cd "$1" && pwd -P)"
cli="${MIST_CLI:-$(find "$repo/Source/Mist.CLI/bin/Debug/net10.0" -name mist.dll -not -path '*/publish/*' -print -quit)}"
rm -rf "$folder/generator" "$folder/source" "$folder/bin" "$folder/csharp"
mkdir -p "$folder/source"

dotnet "$cli" build "$tool/Generator" --quiet --output "$folder/generator/csharp" --bin "$folder/generator/bin"
dotnet "$folder/generator/bin/StormMistTarget.dll" \
    "$repo/Source/Mist/Grammar/Mist.storm" Mist.Common.Source.NodeOrigin "$folder/source"

cat > "$folder/source/mist.toml" << EOF
name = "MistStormTarget"
output_type = "library"

[references]
"MistStormSeam" = { path = "$tool/Seam/MistStormSeam.csproj" }
EOF
dotnet "$cli" build "$folder/source" --quiet --output "$folder/csharp" --bin "$folder/bin"

{
    printf 'mist %s\n' "$(git -C "$repo" rev-parse HEAD)"
    printf 'storm %s\n' "$(git -C "$repo/Source/Storm.SourceGenerator" rev-parse HEAD)"
    printf 'compiler %s\n' "$cli"
    (cd "$folder" && shasum -a 256 source/*.mist bin/MistStormTarget.dll)
} > "$folder/provenance.txt"
cat "$folder/provenance.txt"
