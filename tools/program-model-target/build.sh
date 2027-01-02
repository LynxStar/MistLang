#!/bin/bash
# Builds the Mist ProgramModel slice: tools/program-model-target/build.sh <storm-target bin folder> <folder>
# MIST_CLI names the compiler's mist.dll; the default is this checkout's Debug build.
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
tool="$repo/tools/program-model-target"
if [ $# -ne 2 ]; then
    printf 'usage: %s <storm-target bin folder> <folder>\n' "$0" >&2
    exit 2
fi

storm="$(cd "$1" && pwd -P)"
mkdir -p "$2"
folder="$(cd "$2" && pwd -P)"
marker="$folder/.program-model-target"
contents="$(ls -A "$folder")"
if [ -n "$contents" ] && [ ! -f "$marker" ]; then
    printf '%s: not empty and not an earlier output of this script; name a new or empty folder\n' "$folder" >&2
    exit 2
fi
ancestor="$storm"
while true; do
    if [ "$ancestor" -ef "$folder" ]; then
        printf '%s: holds the Storm target this build reads; name another folder\n' "$folder" >&2
        exit 2
    fi
    [ "$ancestor" != / ] || break
    ancestor="$(dirname "$ancestor")"
done

cli="${MIST_CLI:-$(find "$repo/Source/Mist.CLI/bin/Debug/net10.0" -name mist.dll -not -path '*/publish/*' -print -quit)}"
touch "$marker"
rm -rf "$folder/source" "$folder/bin" "$folder/csharp"
mkdir -p "$folder/source"
cp -R "$repo/Source/Mist.ProgramModel/." "$folder/source"

cat > "$folder/source/mist.toml" << EOF
name = "MistProgramModel"
namespace_root = "Mist.ProgramModel"
output_type = "library"

[references]
"MistProgramModelContracts" = { path = "$tool/Contracts/MistProgramModelContracts.csproj" }
"MistStormTarget" = { path = "$storm/MistStormTarget.dll" }
"MistStormSeam" = { path = "$storm/MistStormSeam.dll" }
EOF
dotnet "$cli" build "$folder/source" --quiet --output "$folder/csharp" --bin "$folder/bin"

{
    printf 'mist %s\n' "$(git -C "$repo" rev-parse HEAD)"
    printf 'compiler %s\n' "$cli"
    (cd "$folder" && find source -name '*.mist' | sort | xargs shasum -a 256)
    (cd "$folder" && shasum -a 256 bin/MistProgramModel.dll)
} > "$folder/provenance.txt"
cat "$folder/provenance.txt"
