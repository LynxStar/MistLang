#!/usr/bin/env bash
set -euo pipefail
tool=$(cd "$(dirname "$0")" && pwd)
bin=$(cd "$1/Test/Mist.Tests/bin/Debug/net10.0" && pwd)
scratch=$(cd "$2" && pwd)
cd "$tool"
mkdir "$scratch/runner"
dotnet build Paths.csproj -c Release -p:TestBin="$bin" -o "$scratch/runner"
cp -R "$bin/." "$scratch/runner/"
cd "$scratch/runner"
rm Mist.Core.dll Mist.Core.pdb
dotnet Paths.dll "$bin" "$scratch"
