#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../../.."
if [[ $(uname -s) == Darwin && ${1-} != --background ]]; then
    exec taskpolicy -a bash spikes/backend/staged/samples.sh --background
fi
export DOTNET_USE_POLLING_FILE_WATCHER=1
unset MIST_STAGED_CENSUS
dotnet build Source/Mist.CLI >&2
cli=$(dotnet msbuild Source/Mist.CLI -getProperty:TargetPath)
export PATH="$(dirname "$cli"):$PATH"
mkdir -p TestResults
work=$(mktemp -d "$PWD/TestResults/staged-samples.XXXXXX")
echo "Outputs in $work" >&2
python3 - "$cli" "$work" <<'PY'
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import subprocess
import sys

cli, work = sys.argv[1], Path(sys.argv[2])
samples = Path("samples").resolve()
projects = sorted(p.parent.relative_to(samples) for p in samples.rglob("mist.toml")
                  if p.parent != samples / "AllFeaturesV2"
                  and not {"out", "bin", "obj"}.intersection(p.relative_to(samples).parts))


def run(project, command, pipeline):
    directory = work / project / pipeline
    directory.mkdir(parents=True)
    result = subprocess.run(["dotnet", cli, command, samples / project, "--quiet", "--pipeline", pipeline,
                             "--output", directory / "out", "--bin", directory / "bin"],
                            cwd=directory, capture_output=True)
    (directory / "stdout").write_bytes(result.stdout)
    (directory / "stderr").write_bytes(result.stderr)
    (directory / "exit").write_text(str(result.returncode))
    return result


def message(result):
    text = (result.stderr or result.stdout).decode(errors="replace")
    diagnostic = re.search(r"error (MIST\d+: .*|CS\d+: .*)", text)
    if diagnostic:
        return diagnostic.group(1)
    return next(iter(text.splitlines()), f"exit {result.returncode}")


def compare(project):
    manifest = (samples / project / "mist.toml").read_text()
    command = "build" if 'output_type = "library"' in manifest else "run"
    if project == Path("Testing"):
        command = "test"
    standard = run(project, command, "standard")
    staged = run(project, command, "staged")
    if staged.returncode:
        first = message(staged)
        if first.startswith(("MIST0003:", "CS")):
            return "fails to compile", first
        if first.startswith("MIST") and not first.startswith("MIST0423:"):
            return "refused", first
        return "differs", f"staged {first}"
    if standard.returncode:
        return "differs", f"standard {message(standard)}"
    if command == "run" and staged.stdout != standard.stdout:
        return "differs", "stdout"
    return "matches", {"test": "tests pass", "build": "library builds", "run": ""}[command]


with ThreadPoolExecutor(max_workers=4) as pool:
    results = list(pool.map(compare, projects))
counts = Counter(status for status, _ in results)
print("# Staged sample comparison\n")
print(f"**{len(results)} projects** across both pipelines.\n")
print("| matches | differs | refused | fails to compile |")
print("| ---: | ---: | ---: | ---: |")
print(f"| {counts['matches']} | {counts['differs']} | {counts['refused']} | {counts['fails to compile']} |\n")
print("Run `spikes/backend/staged/samples.sh` with .NET 10 to regenerate this table. "
      "Each executable must exit successfully with byte-identical stdout. "
      "Libraries compare build success, except `Testing`, which runs `mist test`. "
      "A shared entry-point refusal counts as refused. "
      "The [census](CENSUS.md) covers `AllFeaturesV2` separately.\n")
print("| Project | Staged result | First diagnostic or comparison |")
print("| --- | --- | --- |")
for project, (status, detail) in zip(projects, results):
    cell = detail.replace("|", r"\|")
    print(f"| `{project}` | {status} | {cell} |")
PY
