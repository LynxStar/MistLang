# Step 5 places

MIST-4645 compares the standard pipeline at `81bc2332d` with `2c43b34e1`.
The [place inventory](../facts/PLACES.md) links each reader to its source.
The same [source projection](../../../../Source/Mist/ProgramAnalysis/Content/SourcePlace.cs)
serves the rules that run before a graph exists and the producer of the
closed [step content](../facts/CONTENT.md). No emitter change was needed.

## Measurements

| Measure | Before | After |
|---|---:|---:|
| Functions deriving places outside Content and Flow | 148 | 0 |
| ProgramAnalysis C# files | 512 | 516 |
| ProgramAnalysis C# lines | 87,377 | 87,402 |
| All tracked lines under ProgramAnalysis including instructions | 87,455 | 87,480 |

The line counts use tracked files at both revisions and include final
lines without a newline. The function count is a source audit of the
inventory below. It counts a named method once when it identified a
storage shape, selected a root, followed a receiver or normalized or
compared projections independently. A local predicate belongs to its
enclosing method. Parentheses distinguish overloads or files. The count
includes former shared producers such as `TupleStorage` and the old
ordinal lookup for a returned field. A dash covers consumers outside
the count, including graph construction and lowered operands.

Reading a single bound declaration, traversing the graph, checking
permissions, tracking values, formatting a name or deciding a lifetime
from an identified place does not count as independently finding that
place. Zero refers to the listed derivations. Rules still supply their
own constraints and state. For example, ownership supplies the tracked
roots and fields to the selection projection, and refinement supplies
the bindings for a point in the body.

## Readers

Each row gives the counted functions at the starting revision and the
answer used today. The [source anchors](../facts/PLACES.md#answers-and-source-anchors)
use the same IDs.

| Reader | Before | Count | Now |
|---|---|---:|---|
| P01 · Reference location | `NotALocation`, `HoldsElements` | 2 | The source field’s value holder, ref result, intrinsic element and recovery status feed the location refusal. |
| P02 · Assignable destination | `NotAssignable`, `ReturnedReference` | 2 | `WriteThrough`, property, extension and index endpoints feed setter and copied-holder checks. |
| P03 · Readonly destination | `ReadonlyReference`, `ReceiverSet`, `Of`, `Hit`, `Constructs` | 5 | Result modifiers, value receivers and constructor targets supply the readonly walk. |
| P04 · Exchange operand | `NotAnOperand`, `NotReplaceable`, `ReplacedProperty`, `InvalidPath`, `Unnamed`, `IsElement` | 6 | `Normalized` endpoints, `ExchangeHops` and `ExchangeRoot` supply the path for pack, conditional and auto-property rules. |
| P05 · Exchange identity and overlap | `SameLocation`, `Holds`, `Element`, `Receiver`, `StaticField`, `Normalized`, `SameIndex` | 7 | `PlaceIdentity` compares paths and folded indices. `PlaceBindings` supplies proven referents for takes. |
| P06 · Local assignment path | — | 0 | Source local and nonconditional value field lead to `Keys` for tuple and pack components. |
| P07 · Direct constructor storage | `IsThroughThis`, `Storage(lookup)`, `StoragePart`, `IndexOf`, `DirectStorage`, `NamesCurrentClosing` | 6 | `DirectStorage`, `IsThroughThis` and `TupleField` supply this or the current static closing and its storage parts. |
| P08 · Direct refinement holder | `Named`, `Holder` | 2 | `Holder` retains a local or an implicit or explicit self field. |
| P09 · Unnamed/captured refinement storage | `Referenced` | 1 | `Referenced` keeps a local or canonical field while dropping its receiver for invalidation. |
| P10 · Refinement reach and ref contributors | `Reach`, `Owned`, `Distinct`, `ReturnsRef`, `Store` | 5 | Holders, tuple projections, `RefCall`, `WriteThrough` and bound inputs feed reach. Compound targets lose freshness. |
| P11 · Returned ref origin | `Named`, `Member`, `Hop`, `Receiver`, `Held(parameter)`, `Held(local)`, `FieldArgument` | 7 | The source field, receiver, parameter, ref call and `ArgumentInput.For` feed return summaries. `MayWriteThrough` checks redirected slots. |
| P12 · Flow fact key | `FieldOf`, `ControlledMember`, `Held`, `Holder(FactReading)`, `Holder(Terms)` | 5 | `CanonicalField` and local, property and dependent declarations feed point-specific keys with bindings and receiver values. |
| P13 · Tuple slot projection | `Projection`, `ByValueLocal`, `IsByValuePlace`, `PositionalField` | 4 | `TupleField` resolves positions. `Projection` filters failed, conditional and ref hops and `ByValueLocal` restricts roots. |
| P14 · Readonly receiver path and view | `PathOf(recursive)`, `ReceiverOf`, `InstanceOf`, `IsView` | 4 | Selected leaves and the source receiver, index and result mode supply paths to local roots and view crossings. |
| P15 · Ref result classification | `IsReference` | 1 | `ReturnsRef` answers the result convention independently of permissions. |
| P16 · Direct reference receiver | `IsReadOf`, `ClassSlot`, `IsCopied`, `Transient`, `IsSelectedField`, `ReachesField`, `IsDirect` | 7 | Selected members, conditional receivers, value holders and location verdicts feed directness, copy and suspension checks. |
| P17 · Selected owned places | `Resolved`, `PlaceOf`, `Same` | 3 | `Selection` compares all surviving local and field paths with ownership predicates supplied by `SelectedPlaces`. |
| P18 · Captured/escaped root | `Root`, `ReceiverOf` | 2 | `ValueRoot` follows held-by-value receivers. The explicit receiver query excludes calls. |
| P19 · Storage ownership origin | `Of`, `OfStorage`, `IsOwnedSlot`, `OfReferent` | 4 | Source fields, locals, backing and ref results feed origin propagation through holders and copies. |
| P20 · Value name and returned referent | `PlaceOf`, `SelectedValue` | 2 | Unwrapped and selected place endpoints feed receiver ownership and value-flow queries, including returned names. |
| P21 · Owned place / operand | `Accessed`, `Accessing`, `IsNamed` | 3 | Held locals and self supply roots. Member identity, projected storage and `LocalStoragePath.Keys` extend ownership operands. |
| P22 · Lender storage | `Of`, `Position` | 2 | Field and backing projections, array element and `PlaceIndex` preserve the evaluated receiver and the offset direction for loans. |
| P23 · Retained element location | `StoragePlace`, `ArrayPlace` | 2 | The array and field paths supply a retained slot where proved and a coarse owner otherwise. |
| P24 · Pattern lender projection | `PatternLocation` | 1 | `ReadMember` and `ProjectField` extend the matched scrutinee for a borrowed projection. |
| P25 · Lifetime owner and view | — | 0 | Local, field, receiver, index and ref projections feed tracked targets, views and aliases. |
| P26 · Handled value storage | `StoragesOf`, `PlaceOf`, `IsOwnPlace` | 3 | Local and own-member projections feed handling provenance and alias sets. |
| P27 · Callable value storage | `Position`, `Locations` | 2 | `TupleField` and field and local projections feed possible callable slots. |
| P28 · Stack/frame referent and destination | `Value`, `Referent`, `Destination`, `Depth`, `ValueDepth` | 5 | Instance receivers, fields, locals, elements and calls feed escape destinations and referent depth. |
| P29 · Task holder | — | 0 | Local maps a direct reference to a local or its parameter for task duties. |
| P30 · Unknown view paths | `PathOf`, `CopyWritten`, `CopyAssigned`, `Target`, `CopyOf`, `HeldCopy` | 6 | `ValueFields`, value holders, intrinsic elements and selected members bound the unknown-carrying segment. |
| P31 · Out argument acquisition | — | 0 | `ArgumentInput.IsOutput` selects acquisition. `Outputs` feeds normal-return writes through the assignment paths. |
| P32 · Staged place dispatch | — | 0 | `Content.Location` supplies a `FlowPlace` to `Acquire`, including storage, parts, payload, return convention and hops. |
| P33 · Staged chosen locations | — | 0 | `ChosenPlaceOf` consumes the selection plan and its alternatives. |
| P34 · Staged stable reads | — | 0 | `LoweredReads` settles components of already lowered operands. |
| P35 · Staged place variants and roots | — | 0 | Local, member and payload operands can retain a local root. Static, element and chosen places have no local root. |
| P36 · Staged exchange and release target | — | 0 | Ordered content stores and lowered destinations drive swaps, replacement and lifetime flags. |
| P37 · Storage closing and declaration | `Through`, `Declaration(expression)`, `Declaration(lookup)`, `Reached`, `Path` | 5 | `Through`, `PlacePaths.Declaration`, `MemberOf` and `BasePath` preserve declared storage, use site and base closing. |
| P38 · Ownership setter/alias storage | `Storing`, `AliasedStorage`, `BoundStorage`, `StorageMember` | 4 | Member and receiver projections supply setter storage and alias roots. |
| P39 · Array field name | `ArrayName`, `FieldOf`, `ThisField` | 3 | Local, field and self projections distinguish tracked array names from general field declarations. |
| P40 · Length and dependent slot reads | `Parameter`, `Refused` | 2 | `Dependent`, `Holder` and `OwnMember` supply slot identities and held lengths or refused slices. |
| P41 · Owned slots | `OwnedSlot`, `IsOwned` | 2 | Owned slot classification uses selected fields, properties and receiver types. |
| P42 · Readonly inference and writes | `Writes`, `StoresUnowned`, `HolderOf`, `StoresInThis`, `Privileged`, `Rooted`, `Target`, `Written` | 8 | Own targets, locals, value holders and fields supply effects and privileged initialization checks. |
| P43 · Purity and exit storage | `IsValueStorage`, `JudgeNode`, `JudgeAssignment`, `ExitDrops` | 4 | Value storage, own members and accessed receiver paths feed mutation and drop judgments. |
| P44 · Range and length keys | `SymbolOf`, `ReceiverOf`, `Of(Lengths)`, `ReceiverStorage` | 4 | The source receiver and non-ref declaration key range bounds, tracked lengths and receiver state. |
| P45 · Member dependencies | `ReadsNothingWritable`, `ReadsOwnState` | 2 | Selected fields and own members supply stability and own-state queries. |
| P46 · Other ownership paths | `Pass`, `RetainedField`, `SwitchFieldOwner` | 3 | Parameter, field and `FieldRoot` projections feed argument, relocation and switch ownership. |
| P47 · Lifetime and pattern consumers | — | 0 | `FieldRoot`, `ConstructedHere`, `OwnMember`, field and ref results supply replacement, release and handoff checks. |
| P48 · Getter and runtime reads | `Of(CallableGetter)`, `Of(LiftedReturns)`, `IsReadAtRunTime` | 3 | Property, call and member projections identify getter storage, returned reads and runtime access. |
| P49 · Position and receiver permissions | `MemberOf(pattern)`, `HolderOf`, `JudgeAccessor`, `MaySet`, `OfSelected`, `WriteThrough` | 6 | Member, receiver and reference projections feed accessor, readonly frame, constrained receiver and parameter permissions. |
| P50 · Content producers | — | 0 | `SourcePlace` supplies open nodes and selected members. `FlowContent` closes the types and adds ordered parts and alternatives. |
| P51 · Reachable receivers | `ReceiverOf`, `KeepsReceiver` | 2 | The source receiver of a member or index and its declaration feed object privacy checks. |
| P52 · Return remedy | `RootedAtThis` | 1 | `FieldRoot` with static hops allowed preserves the root test used to suggest a remedy. |
| P53 · Graph acquisition and held reads | — | 0 | Nested tuple storage, narrowed receivers, `ReturnsRef` and `AccessorSlot` feed acquisition and retention of reads. |

## Corrections

The first number is the exit status. A success shows its stdout line
with empty stderr. A refusal shows the diagnostic on stderr and the
line and column, with empty stdout. [The dispositions](../facts/PLACES.md#one-answer-is-wrong)
link to the deciding requirements and controls.

| ID | Probe | Before | After | Rule |
|---|---|---|---|---|
| P-E1 | [OutInitializes](../facts/programs/OutInitializes/Program.mist) | 1 · MIST0220 at 11:39 | 0 · 9 | Acquire an out destination without reading its old value. Evaluate its receiver and index. Credit the write at normal return.  |
| P-E2 | [TakeSameIndex](../facts/programs/TakeSameIndex/Program.mist) | 0 · 9 | 1 · MIST0519 at 8:9 | Compare folded integral offsets on the same receiver with the same index direction. Keep evaluation parts in source order.  |
| P-E3 | [TakeRefAlias](../facts/programs/TakeRefAlias/Program.mist) | 0 · 9 | 1 · MIST0519 at 9:9 | Resolve the active ref cell. A take into the fixed storage it already names violates distinctness.  |
| P-E4 | [ReturnedAfterRebind](../facts/programs/ReturnedAfterRebind/Program.mist) | 0 · 9 | 1 · MIST0272 at 22:18 | A store through a rebound ref may redirect a parameter. The return summary must then allow the field on another receiver.  |
| P-E5 | [CompoundReceiverAlias](../facts/programs/CompoundReceiverAlias/Program.mist) | 0 · 9 | 1 · MIST0272 at 20:18 | A compound store can replace a fresh reference holder. Remove that holder from the distinct allocation set.  |
| P-E6 | [ReturnedPackTail](../facts/programs/ReturnedPackTail/Program.mist) | 0 · 9 | 1 · MIST0272 at 19:18 | Use the actual argument bound to the trailing formal. Its ordinal can fall inside the pack.  |

`OutOverwrite` still prints `9`. `TakeSameIndexLiteral` still reports
`MIST0519` at 8:9. `ReturnedAfterAssignment`, `PlainReceiverAlias` and
`ReturnedPackTailSingle` still report `MIST0272` at 22:18, 20:18 and
19:18 respectively. P-E6 retires the returned-field exception recorded
in [Step 5 arguments](step5-arguments.md).

## Preserved decisions

* The open projection retains the written receiver. Flow closes the
  holder and type, records dereferences, parts and alternatives, and
  accounts for implicit receiver paths. A bare name can still be a
  direct holder even when lowering needs the implicit path.
* A take needs proof of identical storage. The binding flow keeps fixed
  addresses agreed on by all incoming paths and replaces them on rebind.
  It drops uncertain addresses, including a mutable object's field reached
  through a replaceable reference and a dynamically located array slot.
  Equal offsets alone never establish equality of the receivers.
* A returned-field proof needs the opposite guarantee. An alias may
  redirect the slot if a reaching binding allows the write on any path.
  The two analyses use the same ref-bind and ref-rebind step writes, with
  intersection for certainty and union for possibility. Existing direct
  ref exposure remains conservative. Arbitrary runtime aliasing is outside
  what these checks establish.
* Definite assignment credits an output after the arguments and on normal
  return, including construction before initializer entries. A caught
  failure cannot guarantee an assignment. A ref input still reads the old
  value.
* The [intentional differences](../facts/PLACES.md#the-readers-ask-different-questions-on-purpose)
  and unreachable forms remain distinct. P32–P36 consume closed places or
  operands already acquired from them. No reader needed an exception for
  a conflicting decision, and no sample prevented a correction.

## Tests

Counts are methods / runnable cases. Each class declares one tier.
A theory counts as one method and each inline data row counts as a case.

| Class | Tier | Before | After | Removed | Added |
|---|---:|---:|---:|---:|---:|
| ExchangeDecisionTests | 1 | 21 / 33 | 19 / 31 | 2 / 2 | 0 / 0 |
| StorageLocationTests | 1 | 6 / 65 | 6 / 65 | 0 / 0 | 0 / 0 |
| Tier 1 total | 1 | 27 / 98 | 25 / 96 | 2 / 2 | 0 / 0 |
| ExchangeRefusalTests | 2 | 27 / 36 | 28 / 40 | 0 / 0 | 1 / 4 |
| PlaceFlowTests | 2 | 0 / 0 | 5 / 8 | 0 / 0 | 5 / 8 |
| Tier 2 total | 2 | 27 / 36 | 33 / 48 | 0 / 0 | 6 / 12 |
| All changed files | | 54 / 134 | 58 / 144 | 2 / 2 | 6 / 12 |

The Tier 1 static-field comparison is covered by the closing cases.
The former ref-local test knew only the symbol and could not establish
the active binding. Identity and write-through cases now exercise the
producers directly, including the folded index and a distinct receiver.
The Tier 2 cases build model nodes by hand for binding joins and rebinds,
out versus ref reads, index evaluation, compound stores, pack suffixes
and a rebound alias with and without a store. No added test compiles a
program. Tiers 3 through 6 are unchanged.

## State

No new field has a writer outside construction. `SourcePlace` and `PlaceIndex`
are readonly records. `PlaceBindings` and its possible-alias lattice capture
their inputs at construction and pass immutable sets or maps through the
solver. `BodyHolders` receives its graph provider in its constructor. The
self-take result belongs to one analysis invocation.

A source search under `Source/Mist` found no thread-static, thread-local
or async-local fields. `TreeBuilder.Contexts` describes an `AsyncLocal` in
emitted code. Reflection over Mist.Core found 974 static fields on
non-generated types in ProgramAnalysis, ProgramModel and Backends,
including 791 constants. All remaining fields are init-only. The
metadata check covers assignment to fields. Review of the changes found
no writes through shared static references.

## Verification

Verification ran under `taskpolicy -a` on macOS arm64 with .NET SDK
10.0.113 and a temporary SDK pin. The ledger and project comparison
used `DOTNET_USE_POLLING_FILE_WATCHER=1`.

* `dotnet build Mist.slnx` succeeded with zero warnings and errors.
* `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
* `tools/test-ledger/run.sh Mist.slnx` ran the full `dotnet test Mist.slnx`.
  All 29,351 tests passed in 100 seconds. The ledger at
  `TestResults/ledger/20261227-231738-3-PhZube` records 28,037 Mist, 333 CLI,
  935 Storm generator and 46 Storm consumer tests. Its failure file is
  empty. The TRX results confirm all 144 cases in the changed classes and
  `Testing_RunsUnderTheTestCommand` passed.

The comparison build preceded the final sorting of two namespace
imports. The full suite rebuilt the sorted source. The comparison
used the same working paths, the built CLI and `--quiet`
for all 365 tracked manifests. The two bridge apps ran with fresh build
directories and `MistCommand` for nested builds. The CLR receiver probe
used the [fixture setup](../facts/CALLS.md#standard-pipeline-probes).
`Testing`, `CSharpReferences/Lib`, `EfCoreMigrations/App.Data` and
`GrowingUse` used `build`. The last still reports `MIST0736` for unbounded
specialization. The remaining 361 used `run`. Equality requires matching
exit status and byte-for-byte stdout and stderr.

| Manifest root | Count | Identical | Exit 0 before | Exit 0 after |
|---|---:|---:|---:|---:|
| samples | 125 | 125 | 121 | 121 |
| spikes/backend/staged/programs | 201 | 201 | 188 | 188 |
| spikes/backend/staged/facts/programs | 39 | 33 | 20 | 16 |
| Total | 365 | 359 | 329 | 325 |

Only P-E1 through P-E6 changed. The four standalone samples with no
entry point (`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`)
still report `MIST0108`. Both runs of `AllFeaturesV2` exited 0 with empty
stderr and matched all 112,314 bytes of the unchanged baseline. The
comparison covers these manifests and the tests cover their individual
invariants. Neither proves equivalence on every possible input. The
staged emitter, Storm submodule and sample sources are unchanged.
