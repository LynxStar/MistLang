# MIST-2459 reproducibility bundle

This is measurement evidence, not a work ledger. Source is
`2f66b1d1e3f758cd45e3281fde05699789ef8840`; run is
`cea02fd4-2830-4159-97d6-43b3639d8b8d`; worker Session is
`22b94114-7695-46f9-8dc7-0747b8a7e2e5`. The native origin is
`developer-wait-baseline` (`9ff8202f-5f91-4674-b74c-3da0c8cdc920`).

## Encoding

`executions.json.gz` is deterministic gzip (level 9, mtime 0), JSON with an outer
schema-1 string dictionary and a schema-4 relational payload. Python 3 standard
library is sufficient. The authoritative codec is `../../profile_codec.py` and
the projector is `../../profile_extract.py`. Decode with:

```python
import gzip, json, sys
sys.path.insert(0, "tools/test-ledger")
from profile_extract import expand
from profile_codec import unpack
attempts = unpack(expand(json.loads(gzip.decompress(open(
    "tools/test-ledger/results/2f66b1d1-cea02fd4/executions.json.gz", "rb").read()))))
```

The projection preserves ordered attempts, ordered TRX files, every ordered
definition, entry and execution, duplicate multiplicity and execution-to-definition
mapping. It retains all definition attributes and child elements (including
method/class/parameter display identities), every execution attribute (including
original IDs, durations, start/end timestamps and timezone), assembly counters,
run timestamps/attributes, summary attributes/details, nonpassing/error output,
ledger summaries/failures, wrapper status/time, preparation outcomes, environment
allowlist, bounded load observations and provenance hashes/sizes/paths. XML row
order supplies ordinals. No rows are fabricated for missing assemblies.

Relational packing shares complete definition templates across attempts, retaining
each definition's execution reference separately. Original UUIDs are stored once
as concatenated 16-byte values in base64 per assembly. Execution rows retain
definition and execution indices, duration in 100 ns ticks, start/end offsets in
100 ns ticks from a retained origin and timezone, remaining attributes and output.
Common execution attributes are factored per assembly. Nonconforming clock strings
stay verbatim. Unpacking restores the original strings and dictionaries; extraction
checks exact projection equality before and after both packing and gzip readback.
The outer dictionary represents strings as `{"s": index}`; keys remain literal.

Integer columns use base64 of unsigned LEB128 streams. Zero means missing; other
values encode zigzag of the difference from the previous nonmissing value, plus
one. End-time columns store the difference from start plus duration; the decoder
reconstructs the exact original offset. Execution/entry definition references are
factored through their existing execution mappings with explicit exceptions.
Definition groups factor common XML shapes, constant leaves and dictionaries of
varying leaves, preserving original global and per-attempt order through index
streams. UUID columns use exact lowercase UUID bytes. Every transformation is
checked against the original projection, not only against aggregate counts.

Deliberately omitted XML: XML namespace syntax, indentation tails, declaration,
test-list names, deployment/settings/collector configuration, attachments and
repeated successful per-execution stdout. The settings are instead identified by
the committed source/configuration manifest. These inputs do not promise archival
access to omitted XML. They cannot establish seed values absent from runner output,
successful stdout contents, or behavior beyond the unchanged tests/assertions.
Parameter identities are the adapter's exact display strings, not serialization
of arbitrary test argument objects.

## Attribution

`attribution.json.gz` is counter-schema 1. It contains every measured source site,
not a top-N list. Each site's input row is
`[assembly,site,count,inclusiveTicks,directChildUnionTicks,globalAllocationDeltaSum]`.
Analysis recomputes exclusive ticks as inclusive minus child-union ticks, all
aggregate distributions/counts and seconds from the retained frequency. Complete
metric observations retain their original values, owner IDs and owner elapsed
when available; every explicit spawn and every process/GC snapshot/provenance
record remains retained. Synthetic analyzer-duration controls remain inputs and
are distinguished from runtime stopwatches in the report.

The source normalizer checks every counter field against the complete event-derived
analysis, all metric/spawn/snapshot observations and exact observed counts. Final
cohorts have contiguous parts, zero pending observations and recorded/scope count
equality. `attribution-validation.json.gz` also names the empty file in an excluded
capture; no source observations are fabricated for it. Full per-call source event
timelines and parent IDs remain ignored diagnostics. They are not required to
recompute the stated aggregate attribution; no individual source-call tree or
per-call source duration distribution is claimed. Complete test-case execution
timelines remain durable without that restriction.

The ignored event-stream representation is columnar schema 1. Numeric scopes are
`[id,parentId,site,entryThread,startTick,endTick,globalAllocationDelta]`; metrics are
`["metric",scopeId,name,values]` and spawns are
`["spawn",site,tick,childPid,fileName,arguments]`. Integer columns use the same
lossless varint codec. This scratch format supports validation and future debugging,
but it is not a publication input. Source-site/exclusion inventory and the complete
temporary main/submodule patches are retained separately for independent review.

Scopes overlap. Child interval unions are clipped to their parent within each
assembly before counter extraction. Cross-assembly source trees overlap even in
one testhost. Global allocation deltas include concurrent work and probe overhead;
only latest snapshots of distinct PIDs are aggregated as process totals. GC pauses
also overlap elapsed spans and other processes. Implicit constructor body timers
exclude allocation/preceding initializers; explicit constructor and initializer
counters identify those separately. Framework setup, uninstrumented native/runtime
children, early/late process work and unsupported source-call distributions remain
reported limits.

## Commands and controls

Initialize the pinned submodule, restore and build once, then use the wrapper. It
performs the same successful untimed `dotnet build Mist.slnx` before every ledger
invocation, forces polling file watchers and records the ledger's macOS node-reuse
default. Debug/default framework/architecture and xUnit scheduling remain intact.
Never run timing concurrently with another build/suite or terminate others.

```bash
git submodule update --init --recursive
DOTNET_USE_POLLING_FILE_WATCHER=1 MSBUILDDISABLENODEREUSE=1 dotnet restore Mist.slnx
DOTNET_USE_POLLING_FILE_WATCHER=1 MSBUILDDISABLENODEREUSE=1 dotnet build Mist.slnx
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts build-inclusive bi-warmup --warmup
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts build-inclusive bi-1
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts build-inclusive bi-2
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts build-inclusive bi-3
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts test-only to-warmup --warmup
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts test-only to-1
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts test-only to-2
python3 tools/test-ledger/profile_capture.py TestResults/profile/attempts test-only to-3
```

The whole ledger subprocess inherits stdout/stderr. Preparation/build/test logs
and raw TRX stay ignored in `TestResults/`. Component baseline durations use the
MSBuild-reported elapsed time and ledger's whole-second test duration; wrapper
elapsed includes startup and final reporting. Attribution-only component timing
adds a separately identified subprocess timer, with the same patch in its controls.

The reversible probe uses the SDK's bundled Roslyn assemblies, without new NuGet
dependencies. Build/apply it only after timed baseline invocations have ended:

```bash
dotnet build tools/test-ledger/profile-probe/ProfileProbe.csproj
dotnet run --no-build --project tools/test-ledger/profile-probe -- "$PWD"
```

The rewriter backs up every modified source/project under ignored
`TestResults/profile/instrumentation/backup/`. Set `MIST_PROFILE_ACTIVE=0` for the
patched-binary control, then `MIST_PROFILE_ACTIVE=1` and an absolute
`MIST_PROFILE_DIR` for active observations. Both go through the same preparation
and full-suite wrapper. Restore with `python3 tools/test-ledger/profile_restore.py`,
rebuild and verify original binary/input hashes. Reuse passing baseline evidence only when identities match. The report identifies the actual commands and bounded probe adjustments. The component timer patch replaces the ledger step child command with `python3 "$repo/tools/test-ledger/profile_step.py" "$dir" "$@"`, preserving its existing log redirection and applying identically in instrumented captures. The final logger writes bounded parts during execution and a final tail; it does not rely on a large exit-only write.
Do not apply instrumentation to a checkout containing overlapping edits.

Extract only after timing has ended, passing **every** attempt JSON, including any
excluded/failed attempts. Extraction orders them by recorded UTC. Do not commit
the original scratch attempt files or raw TRX/logs.

```bash
python3 tools/test-ledger/profile_extract.py tools/test-ledger/results/2f66b1d1-cea02fd4/executions.json.gz TestResults/profile/attempts/*.json
python3 tools/test-ledger/profile_bundle.py tools/test-ledger/results/2f66b1d1-cea02fd4
python3 tools/test-ledger/profile_analyze.py tools/test-ledger/results/2f66b1d1-cea02fd4/executions.json.gz TestResults/profile/event-analysis.json --probes TestResults/profile/normalized-attribution-events.json.gz
python3 tools/test-ledger/profile_counters.py TestResults/profile/normalized-attribution-events.json.gz TestResults/profile/event-analysis.json tools/test-ledger/results/2f66b1d1-cea02fd4/attribution.json.gz
python3 tools/test-ledger/profile_analyze.py tools/test-ledger/results/2f66b1d1-cea02fd4/executions.json.gz TestResults/profile/analysis.json --probes tools/test-ledger/results/2f66b1d1-cea02fd4/attribution.json.gz
python3 tools/test-ledger/profile_readback.py HEAD tools/test-ledger/results/2f66b1d1-cea02fd4
python3 tools/test-ledger/profile_size.py 2f66b1d1e3f758cd45e3281fde05699789ef8840 HEAD --budget-bytes 16777216
```

Independent review must run its own full unfiltered stratum and decisive
attribution probe, validate the extractor against its own raw TRX, and recompute
the worker checkpoint from Git. This worker checkpoint does not perform or claim
that later workflow stage. No publication is authorized in implementation.

The original 8 MiB limit is revised to 16 MiB by the recorded operator decision in
`budget-authority.json`; it authorizes no upload or publication.
