#!/bin/sh
# Runs one program of the exploration under a time limit: ./run.sh p1-permissions
cd "$(dirname "$0")/../../.." || exit 1
timeout -k 5 300 dotnet run --no-build --project Source/Mist.CLI -- run "specs/packed-structs/explore-groups-programs/$1" --quiet 2>&1 | head -c 1000000
