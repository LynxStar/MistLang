#!/usr/bin/env python3
"""Allow-listed environment manifest for the MIST-3042 capture. No credentials, no full environment.

  environment.py <environment.json>
"""
import json
import os
from pathlib import Path
import platform
import subprocess
import sys

REPO = Path(__file__).resolve().parents[4]
ALLOWED = ("DOTNET_USE_POLLING_FILE_WATCHER", "MSBUILDDISABLENODEREUSE", "LEDGER_NO_BUILD", "DOTNET_GCServer",
           "DOTNET_gcServer", "DOTNET_gcConcurrent", "DOTNET_TieredCompilation", "DOTNET_TieredPGO", "DOTNET_TC_QuickJitForLoops",
           "DOTNET_ReadyToRun", "COMPlus_gcServer", "COMPlus_TieredCompilation", "DOTNET_ROOT", "DOTNET_CLI_TELEMETRY_OPTOUT",
           "DOTNET_NOLOGO", "MSBUILDNODECOUNT", "NUGET_PACKAGES", "VSTEST_HOST_DEBUG", "XUNIT_MAX_PARALLEL_THREADS")


def run(*args):
    try:
        return subprocess.check_output(args, text=True, stderr=subprocess.STDOUT, cwd=REPO).strip()
    except (subprocess.CalledProcessError, FileNotFoundError) as error:
        return f"unavailable: {type(error).__name__}"


def sanitize(text):
    return text.replace(str(Path.home()), "~")


def main():
    info = run("dotnet", "--info").splitlines()
    keep = [line for line in info if any(key in line for key in ("Version:", "Commit:", "RID:", "OS Name", "OS Version", "OS Platform",
                                                                 "Architecture:", "Base Path", "Microsoft.NETCore.App", "MSBuild version"))]
    manifest = {
        "schema": 1,
        "source": {"head": run("git", "rev-parse", "HEAD"), "origin_main": run("git", "rev-parse", "origin/main"),
                   "merge_base_with_origin_main": run("git", "merge-base", "HEAD", "origin/main"),
                   "submodule_status": run("git", "submodule", "status"),
                   "tracked_changes_outside_tools_test_ledger": run("git", "status", "--short", "--", ".", ":!tools/test-ledger"),
                   "source_and_test_tree_equal_to_origin_main": run("git", "diff", "--stat", "origin/main", "--", "Source", "Test", "samples", "stdlib", "Mist.slnx") == ""},
        "sdk": {"dotnet_path": sanitize(run("which", "dotnet")), "version": run("dotnet", "--version"),
                "info_excerpt": [sanitize(line.strip()) for line in keep], "global_json_present": (REPO / "global.json").exists()},
        "host": {"sw_vers": run("sw_vers").splitlines(), "kernel": platform.release(), "machine": platform.machine(),
                 "cpu": run("sysctl", "-n", "machdep.cpu.brand_string"), "logical_cpus": int(run("sysctl", "-n", "hw.ncpu")),
                 "hw_perflevel0_logicalcpu": run("sysctl", "-n", "hw.perflevel0.logicalcpu"),
                 "hw_perflevel1_logicalcpu": run("sysctl", "-n", "hw.perflevel1.logicalcpu"),
                 "memory_bytes": int(run("sysctl", "-n", "hw.memsize")), "python": sys.version.split()[0],
                 "power": [line.strip() for line in run("pmset", "-g", "batt").splitlines()[:1]],
                 "low_power_mode": [line.strip() for line in run("pmset", "-g").splitlines() if "lowpowermode" in line or "powermode" in line]},
        "environment_allowlist": {key: os.environ.get(key) for key in ALLOWED},
        "capture_environment_set_by_wrapper": {"DOTNET_USE_POLLING_FILE_WATCHER": "1", "MSBUILDDISABLENODEREUSE": "1"},
        "cache_policy": "No cache cleared or pre-warmed beyond the first-use restore/build and the untimed preparation build "
                        "before every attempt; NuGet global packages at the default location; bin/obj kept between attempts; "
                        "fresh testhost processes every attempt; OS file cache warm, not controlled.",
        "worktree": "isolated Carbonek Session worktree; path contains spaces; raw ledgers under ignored TestResults/",
    }
    Path(sys.argv[1]).write_text(json.dumps(manifest, indent=1) + "\n")
    print(json.dumps(manifest["source"]))


if __name__ == "__main__":
    main()
