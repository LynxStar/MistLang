# AllFeaturesV2 timing on Virtue

Measurements are from December 4, 2026, on Virtue at Mist revision `4a4d0f67cced51b7af13be22243b084279bf47d5` and Storm revision `86dfd33895ba15ec7a3187e00340b236e666ab19`. The host ran macOS 27.0.1 (26A434), arm64 .NET SDK 10.0.113, MSBuild 18.0.36 and runtime 10.0.13.

The task supplied three historical Virtue wall times of 206.91, 281.62 and 232.71 seconds with polling enabled. It supplied 9.5–10.8 seconds for the same revision on an 18-core MacBook, including about 3.3 seconds in analysis and 2.2 seconds in emission. Those numbers are comparison data from the task brief.

The slowdown reproduced before the sample executable launched. The inherited-policy run was still in emission at the 241.29-second cutoff. Analysis was the largest completed stage at 94.37 seconds, including 51.81 seconds in refinement proving. The same command and output paths under macOS application scheduling completed in **11.28 seconds** with matching baseline output. Grotto’s inherited background process policy is the most likely cause on Virtue.

## Scheduling comparison

The Grotto launch agent plist returned `Background`, and the live service showed `spawn type = background (5)`. The worker, .NET CLI, Mist apphost and Roslyn compiler server showed `PRI=4` with `NI=0` in the host process list. During the slow run, `top -l 2 -s 1 -n 0` measured 29.64% user CPU, 9.20% system CPU and 61.15% idle with a one-minute load average of 83.28. The high load average coincided with substantial idle capacity.

These reads were scoped to the launch-agent process type and selected process attributes:

```sh
/usr/libexec/PlistBuddy -c 'Print :ProcessType' "$HOME/Library/LaunchAgents/com.lynxstar.carbonek.grotto.plist"
launchctl print "gui/$(id -u)/com.lynxstar.carbonek.grotto" | awk '/^[[:space:]]*(type|state|pid|spawn type) = /'
ps -p 90770,47600,47845,48830,46524,48762 -o pid,ppid,nice,pri,state,pcpu,comm
```

A three-pair CPU control ran the same Python loop in the worker shell, alternating the inherited policy with `/usr/sbin/taskpolicy -a` on the new process. The loop starts at `n = 7` and executes `n = (1664525 * n + 1013904223) & 0xffffffff` three million times. Each run produced checksum `741484231`. Wall and process CPU time come from `time.monotonic()` and `time.process_time()` around the loop. The policy wrapper raised the measured process priority from 0–4 to 46 with the same nice value.

| Pair | Inherited wall | Inherited CPU | Application wall | Application CPU |
| --- | ---: | ---: | ---: | ---: |
| 1 | 2.716 s | 0.646 s | 0.170 s | 0.170 s |
| 2 | 2.273 s | 0.614 s | 0.174 s | 0.174 s |
| 3 | 2.563 s | 0.546 s | 0.174 s | 0.174 s |

This isolates a scheduling sensitivity without running the Mist compiler, MSBuild, a file watcher or a network request. The full-run scheduling comparison below uses the same worker and output paths.

## What the timing commands measure

- `dotnet build Mist.slnx` builds the checkout and creates the CLI required by `--no-build`.
- `dotnet run --project Source/Mist.CLI --no-build -- build samples/AllFeaturesV2 --verbose` runs the Mist compiler without executing the finished program. Stage 1 builds the two referenced C# projects and queries their output paths in separate SDK processes. Stage 1.5 restores the sample’s package references. Stage 6 includes writing generated C# and compiling it with in-process Roslyn. See [CSharpProjectBuilder.cs](../../../Source/Mist/Driver/CSharpProjectBuilder.cs#L85), [PackageResolver.cs](../../../Source/Mist/Driver/PackageResolver.cs#L96), [StandardPipeline.cs](../../../Source/Mist/Driver/StandardPipeline.cs#L83) and [CSharpEmitterV2.cs](../../../Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs#L66).
- `dotnet build` on the generated project measures the standalone SDK build. The CLI executes the binary produced by its own in-process backend, so this SDK build is a separate comparison. See [Program.cs](../../../Source/Mist.CLI/Program.cs#L288).
- `dotnet <dll>` measures execution in a new process from the repository root, matching the working directory of the CLI’s child.

## Slow-run reproduction and scheduling intervention

Both commands ran in the same worktree with other sessions active. The output and binary directories were isolated from the regular timing matrix and reused for the comparison. The second command started after the first exited. Other jobs and shared caches remained live.

```sh
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --verbose --output .carbonek/virtue-timing/loaded-out --bin .carbonek/virtue-timing/loaded-bin
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --verbose --output .carbonek/virtue-timing/loaded-out --bin .carbonek/virtue-timing/loaded-bin
```

| Phase | Inherited worker policy | Application scheduling |
| --- | ---: | ---: |
| 0 Cleaning | 0.00 s | 0.00 s |
| 1 Loading | 42.14 s | 1.34 s |
| 1.5 Package Resolution | 11.55 s | 0.42 s |
| 2 Lexing | 1.05 s | 0.05 s |
| 3 Parsing | 16.10 s | 0.75 s |
| 4 Program Model | 48.41 s | 2.35 s |
| 5 Analysis | 94.37 s | 3.42 s |
| Refinement proving within analysis | 51.81 s | 1.84 s |
| 6 Emit | Started, timing censored | 2.24 s |
| Mist build summary | Censored | 10.59 s |
| Outer wall | ≥241.29 s, harness cutoff | 11.28 s |

The slow run spent 213.62 seconds in completed Mist stages alone. The wrapper cut analysis by 90.95 seconds, model building by 46.06 seconds and loading by 40.80 seconds. The application run exited 0 and printed all 2,788 baseline lines after its build summary. Its `time -l` line was `11.28 real 16.07 user 1.18 sys`. The intervention reduced wall time by at least 230 seconds while retaining the same target program and polling setting. Stage 1 can include SDK process overhead. The surrounding stages and the Python loop show the slowdown reaching work that runs outside the SDK and the watcher.

At about 120 seconds the only relevant children were the outer `dotnet run` and the Mist apphost. `dotnet-stack` was unavailable in the worker PATH and the .NET global tools directory. The harness ran `/usr/bin/sample 48787 5 -file <log>` and `/usr/bin/sample 48830 5 -file <log>`. The launcher’s main thread showed `WaitHandle_WaitOneCore → Thread::DoAppropriateWait → _pthread_cond_wait → __psynch_cvwait`. The Mist apphost showed `coreclr_execute_assembly → CorHost2::ExecuteAssembly → Assembly::ExecuteMainMethod → RunMain → CallDescrWorkerInternal → JIT-managed addresses`, with allocation and JIT frames on sampled paths. Native sampling did not resolve the managed method names. The verbose log and sample timestamp place the capture in the program-model stage shortly before analysis. No AllFeaturesV2 process had launched by the cutoff.

The inherited clean solution build was interrupted after 442.77 seconds while waiting for the remaining test assembly to build. It already produced the CLI used in the comparison. Its exit was 1 after interruption, with zero reported warnings and errors. The warmup restart used application scheduling and an unshared compiler, before measuring the incremental solution builds.

For Virtue worker commands, use `/usr/sbin/taskpolicy -a` around the .NET invocation where application scheduling is acceptable. This is a per-invocation workaround. With several workers using it, their workloads compete for the higher-priority CPU time made available to them, including time used by interactive applications. The paired experiment did not change system settings and supports this wrapper for the measured job. A change to the Grotto service configuration would require a separate operator decision and its own multi-worker measurement.

## Repeated phase timings

The matrix uses application scheduling for all rows so the watcher and MSBuild comparisons share a process policy. Times are seconds from `/usr/bin/time -l` unless identified as Mist or SDK timings. Rows ran in sequence, grouped by phase. The application-scheduled solution warmup ran alongside the beginning of the Mist compiler measurements to limit machine time. Warmup completed in 16.94 seconds of MSBuild time with zero warnings and errors.

```sh
/usr/sbin/taskpolicy -a dotnet build Mist.slnx -p:UseSharedCompilation=false -nodeReuse:false -m:1
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build Mist.slnx
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet run --project Source/Mist.CLI --no-build -- build samples/AllFeaturesV2 --verbose
```

| A. Incremental solution build | Wall | User | System | MSBuild elapsed | Warnings / errors |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 1.55 | 1.14 | 0.86 | 1.42 | 0 / 0 |
| 2 | 1.48 | 1.12 | 0.80 | 1.36 | 0 / 0 |
| 3 | 1.49 | 1.24 | 0.82 | 1.37 | 0 / 0 |

All three printed `All projects are up-to-date for restore.` and exited 0.

| B. Mist compiler stages | 1 | 2 | 3 |
| --- | ---: | ---: | ---: |
| 0 Cleaning | 0.00 | 0.03 | 0.03 |
| 1 Loading | 1.37 | 1.40 | 1.29 |
| 1.5 Package Resolution | 0.42 | 0.49 | 0.41 |
| 2 Lexing | 0.05 | 0.05 | 0.05 |
| 3 Parsing | 1.03 | 0.81 | 0.77 |
| 4 Program Model | 3.47 | 2.40 | 2.42 |
| 5 Analysis | 3.90 | 3.59 | 3.58 |
| 6 Emit | 2.50 | 2.26 | 2.23 |
| Mist build total | 12.79 | 11.09 | 10.81 |
| Wall | 13.10 | 11.41 | 11.12 |
| User | 17.28 | 16.32 | 16.17 |
| System | 1.19 | 1.21 | 1.13 |

All three exited 0 with zero Mist warnings and errors. The stage totals exclude CLI startup before the Mist command. Stage 5 leads under both scheduling policies.

### C. Standalone SDK build and compiler server

Commands ran from `samples/AllFeaturesV2/out`, with that generated directory’s SDK `bin` and `obj` removed before each measurement. NuGet’s package and HTTP caches stayed in place.

```sh
cd samples/AllFeaturesV2/out
externals="$(cd ../../../.carbonek/virtue-timing && pwd -P)/externals.targets"
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build AllFeaturesV2.csproj -v:diag -clp:PerformanceSummary
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build AllFeaturesV2.csproj "-p:CustomBeforeMicrosoftCommonTargets=$externals" -v:diag -clp:PerformanceSummary
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build AllFeaturesV2.csproj "-p:CustomBeforeMicrosoftCommonTargets=$externals" -nodeReuse:false -v:diag -clp:PerformanceSummary
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build AllFeaturesV2.csproj "-p:CustomBeforeMicrosoftCommonTargets=$externals" -m:1 -v:diag -clp:PerformanceSummary
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet build AllFeaturesV2.csproj "-p:CustomBeforeMicrosoftCommonTargets=$externals" -p:UseSharedCompilation=false -v:diag -clp:PerformanceSummary
```

The generated project failed as emitted with CS0234 and CS0246 because it omits the external C# assembly references used by `ClrRefInterop` and `ClrCatch`. `ProjectFileEmitter.Emit` writes the package and framework references, while the in-process compilation takes the resolved external assemblies separately. If standalone SDK builds of this generated project need to work, the project emitter would need to write the gathered C# references as well. See [ProjectFileEmitter.cs](../../../Source/Mist/Backends/CSharpTranspiler/Emitter/ProjectFileEmitter.cs#L11) and [CSharpEmitterV2.cs](../../../Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs#L78).

To measure successful SDK compile time and get the direct-run binary, the successful rows imported a scratch MSBuild targets file containing two `Reference` items with `HintPath` entries for `samples/ClrCatch/Foreign/bin/Debug/net10.0/Foreign.dll` and `Test/Mist.Tests.InteropFixtures/bin/Debug/net10.0/Mist.Tests.InteropFixtures.dll`. They retain the standalone C# compiler’s 551 warnings over generated code (CS0219, CS0618, CS8603, CS8604 and CS8605). This diagnostic build uses the already emitted C# and leaves the checkout’s source files untouched. All three unmodified SDK builds reported 11 errors. Repetitions 2 and 3 followed the watcher matrix, which re-emitted the project from the same revision.

```xml
<Project>
  <ItemGroup>
    <Reference Include="Foreign">
      <HintPath>$(MSBuildThisFileDirectory)../../samples/ClrCatch/Foreign/bin/Debug/net10.0/Foreign.dll</HintPath>
    </Reference>
    <Reference Include="Mist.Tests.InteropFixtures">
      <HintPath>$(MSBuildThisFileDirectory)../../Test/Mist.Tests.InteropFixtures/bin/Debug/net10.0/Mist.Tests.InteropFixtures.dll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
```

| Build | Wall (s) | Restore target (ms) | NuGet restored (ms) | CoreCompile (ms) | Csc (ms) | Exit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| As emitted 1 | 1.64 | 248 | 98 | 983 | 982 | 1 |
| As emitted 2 | 0.78 | 224 | 91 | 186 | 185 | 1 |
| As emitted 3 | 0.76 | 219 | 86 | 161 | 160 | 1 |
| References 1 | 1.47 | 225 | 87 | 836 | 835 | 0 |
| References 2 | 1.36 | 217 | 86 | 723 | 722 | 0 |
| References 3 | 1.38 | 218 | 85 | 752 | 752 | 0 |
| References + `-nodeReuse:false` | 1.33 | 230 | 88 | 682 | 681 | 0 |
| References + `-m:1` | 1.46 | 239 | 87 | 712 | 711 | 0 |
| References + `-p:UseSharedCompilation=false` | 2.23 | 216 | 84 | 1,601 | 1,600 | 0 |

The restore target includes MSBuild graph work. `Restored … (in … ms)` measures the project’s NuGet restore inside that target. Each SDK build restored from warm caches. Diagnostic output showed `CACHE https://api.nuget.org/v3/vulnerabilities/index.json` and cached audit data, with no HTTP `GET` or download lines. Periodic `lsof -nP -a -p <dotnet-pid-list> -i` returned no sockets. The observations support a local restore and leave very short unobserved connections possible.

The default SDK logs say `CompilerServer: server - server processed compilation`, including the node-reuse and single-node variants. With `UseSharedCompilation=false`, the log says `CompilerServer: tool - using command line tool by design`. Compared with the 1.38-second median default, node reuse disabled differed by −0.05 seconds and `-m:1` by +0.08 seconds. The unshared compiler added 0.85 seconds wall and 0.849 seconds in `CoreCompile` relative to the median default. Each flag had one repetition. The shared server handles this SDK comparison, while Mist’s in-process Roslyn work in stage 6 does not go through that server.

### D. Direct execution and the watcher

From the worktree root, replace `1` with `0` or use `env -u DOTNET_USE_POLLING_FILE_WATCHER` in place of the leading assignment:

```sh
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet samples/AllFeaturesV2/out/bin/Debug/net10.0/AllFeaturesV2.dll
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l /usr/sbin/taskpolicy -a dotnet run --project Source/Mist.CLI --no-build -- run samples/AllFeaturesV2 --quiet
DOTNET_USE_POLLING_FILE_WATCHER=1 /usr/bin/time -l dotnet samples/AllFeaturesV2/bin/AllFeaturesV2.dll
```

| Timed command | Watcher | Wall | User | System |
| --- | --- | ---: | ---: | ---: |
| Direct SDK DLL, application, 1 | `1` | 0.26 | 0.19 | 0.04 |
| Direct SDK DLL, application, 2 | `1` | 0.25 | 0.19 | 0.04 |
| Direct SDK DLL, application, 3 | `1` | 0.24 | 0.19 | 0.04 |
| Direct SDK DLL, application | Unset | 0.30 | 0.20 | 0.08 |
| Direct SDK DLL, application | `0` | 0.29 | 0.19 | 0.08 |
| Whole CLI run, application | `1` | 11.49 | 16.35 | 1.26 |
| Whole CLI run, application | Unset | 11.82 | 16.68 | 1.30 |
| Whole CLI run, application | `0` | 11.81 | 16.74 | 1.30 |
| Direct Mist DLL, inherited worker | `1` | 2.02 | 0.79 | 0.13 |
| Direct Mist DLL, inherited worker | Unset | 3.11 | 0.94 | 0.39 |
| Direct Mist DLL, inherited worker | `0` | 5.19 | 0.93 | 0.29 |

All 11 commands exited 0 and matched all 2,788 lines in `samples/__baselines__/AllFeaturesV2.out` by line content. None reached 120 seconds. One observation per alternate setting and changing background load limit subsecond comparisons. Switching watcher settings moved the application-scheduled whole run by 0.32–0.33 seconds relative to polling, while changing the scheduling policy with polling held at `1` moved it by at least 230 seconds.

`DelegateFuncConversion.RunDemo` calls `WebApplication.CreateBuilder()` and `Build()` before registering a route with `MapGet`. The default ASP.NET Core builder enables reload-on-change for the JSON configuration and the demo constructs the host without starting the listener. This is the code path relevant to the historical recursion documented in the test instructions. The slow reproduction used polling and had yet to launch the sample at the cutoff. See [DelegateFuncConversion/Program.mist](../../../samples/DelegateFuncConversion/Program.mist#L73), [AllFeaturesV2/Program.mist](../../../samples/AllFeaturesV2/Program.mist#L98) and [Test/AGENTS.md](../../../Test/AGENTS.md#rule-0-run-the-suite-through-the-ledger).

## Host and workspace observations

The worktree is `/Users/lynxstar/Library/Application Support/Carbonek/Grotto/workspaces/fc94553909bc4a85965735c872326b78/repo`. `Application Support` contains a space. The output volume is `/System/Volumes/Data` on `/dev/disk3s5`. Allocation, process and limit snapshots were taken at 00:04:34 EST before the phase measurements and at 00:12:45 EST after the supplemental measurements.

| Command or recorded field | Before | After |
| --- | --- | --- |
| `uptime` | 46 days 12:46, 3 users | 46 days 12:54, 3 users |
| `uptime` load averages | 74.44, 68.24, 59.40 | 75.88, 78.00, 67.98 |
| `sysctl -n hw.ncpu hw.memsize` | 18, 68,719,476,736 bytes | 18, 68,719,476,736 bytes |
| `vm_stat` page size | 16,384 bytes | 16,384 bytes |
| `vm_stat` free pages | 210,927 | 25,348 |
| `vm_stat` pages occupied by compressor | 1,270,878 | 1,313,546 |
| `vm_stat` cumulative swapins / swapouts | 2,528,028 / 2,907,836 | 2,528,046 / 2,907,836 |
| `memory_pressure -Q` system-wide memory free | 62% | 62% |
| `sysctl vm.swapusage` used | 3,590.38 MiB | 3,590.38 MiB |
| `df -h .` size / used / available | 926 / 430 / 466 GiB | 926 / 430 / 466 GiB |
| `mdutil -s /System/Volumes/Data` | Indexing enabled | Indexing enabled |
| `tmutil status` | `Running = 0` | `Running = 0` |
| `find ../.. -maxdepth 2 \| wc -l` | 4,536 entries | 4,536 entries |
| `ulimit -n` | 10,240 | 10,240 |
| `sysctl kern.maxfiles kern.maxfilesperproc` | 491,520 / 245,760 | 491,520 / 245,760 |

`find ../.. -maxdepth 2 -type f | wc -l` returned 1,413 regular files at the follow-up count. `tmutil isexcluded "$PWD"` returned `[Included]`, and the backup daemon was at 0.0% CPU during the matrix. Volume-level indexing was enabled. The process snapshots recorded Spotlight workers and `fseventsd` at low CPU during the slow run, with File Provider and XProtect present and idle in the agent snapshot. Presence and CPU snapshots cannot determine which exact paths those services observed.

To see what was busy during the run, `ps -Ao pid,pcpu,comm` was sampled and ordered by descending CPU. Excluding .NET apphosts and compilers, the leading non-.NET processes in the early slow-run snapshot were Python PID 48762 (99.0%), the capture harness Python process (11.0%), Grotto (7.7%), `sysmond` (5.7%), and Activity Monitor (2.3%). Grotto later reached 29.4% in a sampled row. `mdworker_shared` was 2.2% and `fseventsd` 1.0% in the sample at 35.54 seconds.

The .NET snapshot command was `ps -Ao pid,ppid,pcpu,pmem,etime,time,command`. `lsof -a -p <pid> -d cwd -Fn`, process arguments and ancestors tied jobs to workspaces. Totals are sums of the displayed instantaneous `%CPU`, where 100% represents one logical CPU. Worker nodes are identified by `/nodemode:1`, and zero CPU is an idle proxy at the snapshot.

| Process family | Before count | Before CPU | After count | After CPU | Before at 0% | After at 0% |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Other `dotnet` | 7 | 86.8% | 8 | 385.4% | 6 | 4 |
| MSBuild worker nodes | 27 | 0.6% | 53 | 58.8% | 25 | 47 |
| Other explicit MSBuild | 0 | 0.0% | 0 | 0.0% | 0 | 0 |
| `VBCSCompiler` | 1 | 175.7% | 1 | 0.0% | 0 | 1 |
| `testhost` | 0 | 0.0% | 1 | 37.4% | 0 | 0 |
| Total | 35 | 263.1% | 63 | 481.6% | 31 | 52 |

Before, 14 were attributable to three other session workspaces, 9 to this session’s warmup and 12 were unattributed. After, 30 were attributable to four other workspaces and 33 were unattributed. This includes detached worker nodes whose parent was PID 1, with 11 before and 32 after, all displaying 0.0% CPU. The compiler server can serve multiple workspaces, so it is counted once and left unattributed. Mist apphosts and standalone `csc` executables do not enter these totals.

Other sessions were still active at the end, so a quiet-host comparison was unavailable. Throughout the full-run scheduling intervention, indexing, workspace location, watcher setting, shared tool installation and other workers stayed in place. The paired run and the smaller Python control give the measured effect of changing the command’s scheduling policy with those conditions in place.

Raw session-local command and result logs are in `.carbonek/virtue-timing/`. In particular, `commands.log` pairs command lines with statuses, `before.log` and `final-host.log` hold the host captures, and the `loaded-verbose-run-stack-*.log` files hold the two native samples. The tables above retain the measurements needed to review this report when those local logs are absent.
