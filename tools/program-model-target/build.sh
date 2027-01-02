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
cli="${MIST_CLI:-$(find "$repo/Source/Mist.CLI/bin/Debug/net10.0" -name mist.dll -not -path '*/publish/*' -print -quit)}"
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
