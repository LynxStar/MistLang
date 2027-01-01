# Flow graphs as a compilation value

- `ProgramAnalysisRunner` creates one `FlowGraphs` for the bound model. It
  registers source roots and publishes constructor signatures at the existing
  points. Analysis contexts share that value. Body readers, purity and
  ownership inference, and the lifetime and wait solvers receive it through
  their inputs. The graph object owns the cached readings and the reentrant
  ownership check. The model-to-graphs table is gone.
- Construction and constraint checks that need clone derivation receive
  that value directly. Binding uses the empty derivation for the queries that
  have only declarations. Each outer drop-synthesis operation creates its own
  recursion set and passes it through the field, base and payload walk.
- `StandardPipeline` carries the graphs and slot refinements from analysis
  to emission. Staged `ProgramFacts` uses the graphs for body, loan, release
  and wait facts. Its declaration-only queries keep the same inputs they had
  outside body fact collection.
- Analysis and construction resolve native slots through `NativeSlotFills.Of`
  and its related queries. The old emitter builds its lookup set from those
  decisions when it enters emission.

The old emitter enters the supplied graph value through `EmissionFlow` and
keeps its native-slot lookup in `EmissionNativeSlots`, both under
`Backends/CSharpTranspiler/Lowering`. `EmissionFlow` also keeps a detached
weak-root cache for standalone emission. The name-deferral flag lives in
`Backends/CSharpTranspiler/Emitter/TypeNames.cs`. The first acceptance
criterion governs that move. All 301 compiler thread-static declarations
are in `Emitter` and `Lowering`.

## Other mutable static state

The inventory covers static fields and property backing fields, including
readonly references whose contents are populated after initialization.

| Location | State | Purpose |
| --- | --- | --- |
| `ProgramAnalysis/CompoundAssignments.cs` | `CompoundAssignments.LongForms` | Interns an assignment node for compound-assignment analysis by source expression. |
| `ProgramAnalysis/Facts/Chain.cs` | `Chain.Projections`, `Chain.Pairs` | Cache projected integral sets and pair proofs with their derivation costs. |
| `ProgramAnalysis/Facts/Value.cs` | `Value.nextId` | Assigns IDs used to order symbolic facts. |
| `ProgramAnalysis/Handling/Held.cs` | `HandlingSignature.Nothing.Ambient` backing field | Lazily materializes the empty signature's ambient inputs. |
| `ProgramAnalysis/ReadonlyStorage.cs` | `ReadonlyStorage.Deferred` | Caches the constructor writes deferred for a given analysis context. |
| `ProgramAnalysis/Refinements/BodyHolders.cs` | `BodyHolders.None.objects` lazy value | Resolves the shared no-body holder's object reach to the empty answer. |
| `ProgramAnalysis/Rules/ResultErrorFlow.cs` | `ResultErrorFlow.Yields` | Keeps a stable synthetic local for each replacement expression's returned value. |
| `ProgramAnalysis/SlotFillers.cs` | `SlotFillers.Programs` | Caches slot answers keyed by clone derivation. |
| `ProgramAnalysis/ThisEscapes.cs` | `ThisEscapes.Known`, `ThisEscapes.KnownThroughReceiver` | Cache receiver-escape decisions for members and accessors. |
| `ProgramAnalysis/ThisEscapes.cs` | `ThisEscapes.Summaries`, `ThisEscapes.SummariesThroughReceiver` | Cache member and accessor receiver summaries used to decide escape transitively. |
| `ProgramAnalysis/TypeInitializer.cs` | `TypeInitializer.Keys` | Keeps one static-initializer identity per type. |

Program model tables and shared assembly markers are initialized once and
used as read-only values. The ambient and synthetic assembly markers have
mutable members used on real source assemblies. The compiler leaves those
members untouched on the shared markers.

`LifetimePlan.Empty`, `RefLocalScopes.Empty`, and `Signatures.Empty` are
shared empty answers of types that also support mutable analysis instances.
The production paths that use these sentinels leave their collections
empty. For example, restating a lifetime mark writes only when that mark
already exists.

## Standard AllFeaturesV2 build time

Wall time for three separate `mist build samples/AllFeaturesV2 --pipeline
standard --quiet` invocations per revision, including C# compilation.
Each invocation used fresh output and binary directories. Both captures
used SDK 10.0.113 and macOS background priority.

| Revision | Run 1 | Run 2 | Run 3 | Median |
| --- | ---: | ---: | ---: | ---: |
| Baseline `58e6fd3c4` | 17.240 s | 16.081 s | 15.998 s | 16.081 s |
| Explicit graph handoff | 16.329 s | 15.778 s | 15.795 s | 15.795 s |

All standard builds and the standard run each wrote 248 byte-identical C#
files across the two revisions. The run printed the 112,314-byte
AllFeaturesV2 baseline. Each standard command exited 0 with empty stderr.
The staged census also matched byte for byte across all 9,721 lines.

## Staged parity

The capture used the same input and output paths on both revisions.
Executables used `run` and libraries used `build`. For each invocation the
comparison checked the exit status, stdout, stderr, generated paths and C#
bytes.

| Inputs | Exit 0 | Exit 1 | Exit 134 | C# files |
| --- | ---: | ---: | ---: | ---: |
| 125 staged programs | 116 | 8 | 1 | 343 |
| 39 staged fact programs | 18 | 21 | 0 | 30 |
| 125 sample manifests | 79 | 46 | 0 | 647 |

All process results matched. The only C# differences were permutations of
the same forwarding methods in the two files listed in [state.md](state.md).
The comparison checked each of those method bodies and the surrounding file
bytes. The separate staged `mist test samples/Testing` run passed all five
tests on each revision. Its emitted C#, exit status and stderr matched, and
stdout varied only in the restore and test durations.

The solution build passed with zero warnings. The full solution format
check passed, and the test ledger recorded 39,763 passing tests with zero
failures or skips.
