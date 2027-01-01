# Properties and indexers

MIST-4606 adds **538 lowered statements** and **152 lowered bodies** on `spike/staged-properties`. The comparison starts at `8663bd457`. Seven more samples run whole. The remaining two member assignments in the brief depend on selecting static storage by a runtime value.

## What moved

I ran the [census](../CENSUS.md) on both builds of `samples/AllFeaturesV2` with .NET SDK 10.0.113. The body counts below use [measure.py](../measure.py) to group messages. A body can have several blockers. “Now lower” counts complete bodies among the original rows, even if another construct also had to move. The last two rows count distinct declaration refusals by owner, member, origin and message. That gives 73 property declarations across 51 owners, with 42 different messages, in place of the brief's estimate.

| Original blocker | Before, bodies / statements | Now lower, bodies / statements | Same blocker left | Assessment |
| --- | ---: | ---: | ---: | --- |
| `property without a standalone getter` | 68 / 1,610 | 17 / 151 | 0 | Brought over. Automatic, mixed, explicit, contract and supplied accessors have separate read and write keys. |
| `indexer without a standalone getter` | 35 / 894 | 8 / 244 | 0 | Brought over. The selected overload supplies getter, setter or both, including reference results. |
| `assignment: target MemberAccessExpression` | 29 / 501 | 14 / 89 | 2 | Partly. Acquiring the holder preserves addresses through fields and returned references. Two dependent static fields still require captures. |
| `missing getter body` | 25 / 442 | 8 / 29 | 0 | Brought over. Supplied members use C# access, abstract slots use dispatch and automatic members use storage. |
| `assignment: target PropertyReferenceExpression` | 11 / 63 | 6 / 9 | 0 | Brought over. Implicit receivers, backing storage, constructor assignments and setter calls share the write order. |
| `property … without a standalone getter` | 73 declarations | — | 0 | Brought over. Closure queues the declared accessors and backing initializers. |
| `indexer` | 13 declarations | — | 0 | Brought over. Single-parameter instance indexers on classes, structs and abstracts use method keys. |

The separate `assignment: target IndexExpression` row went from 21 bodies / 581 statements to zero occurrences. Seven of those bodies (234 statements) now lower.

## Census and remaining limits

| Revision | Bodies reached | Lowered | Refused | Statements reached | Lowered | Refused | Declaration refusals | Waiting |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Base | 2,148 | 1,486 | 662 | 10,436 | 3,473 | 6,963 | 344 | 71 |
| With accessors | 2,266 | 1,638 | 628 | 10,629 | 4,011 | 6,618 | 260 | 76 |

Matching by closed owner, member, origin and statement count gives a unique match for every old body. All 1,486 previously lowered bodies still lower. Of 662 refusals, 57 now lower (415 statements). Another 95 of 118 newly reached bodies lower (123 statements). Both censuses had zero check rejections and zero crashes. The census stops after stage 4.

The five body rows cover 127 distinct bodies (2,197 statements). Of these, 50 now lower (357 statements). The remaining 77 include generic constructions (38), local functions (11), enums (8), types still open after substitution (8), non-primitive built-in operators (7) and enum access (7). The counts overlap. Other obstacles include base constructor layout, result expressions, conversions, context bindings, slices and optional list patterns. Across **all** 628 refusals, the leading causes are arrays or spans (125), generic constructions (89), result construction (57) and enums (55).

- In `RuntimeDependentValues`, `ClosingComposition.TupleEntries` writes `TupleStore<size>.Stored` and `S.Domains` writes `PointCounter<p>.hits`. A single shared static would conflate distinct runtime closings. Both retain the member-target refusal.
- The 23 new refusals include array/span and enum signatures and the bodyless `Counter` slots in `ExplicitClosingImplementations`. Generic abstract closings still need conformance support.
- Slices, additional dependent captures, arbitrary computed `Index` offsets, open/output/cloned index inputs and collection initializer blocks remain outside this lowering. Compound stores keep the existing restrictions on declared operators, guarded remainders and re-read targets.
- The existing `ExchangeDecision` admits replacement of automatic storage and excludes property and indexer operands from swaps. Swapping two properties with `:=:` produced `MIST0516` on both pipelines. The probe uses legal `=:` replacement. No analysis rule was relaxed.

## What runs

All eleven [programs](../programs/) exit 0 on both pipelines with byte-identical stdout and stderr. The base staged compiler refused ten with `MIST0736`. It ran `PropertyReference` but printed 0 after writing a copy.

| Program | Observable result, in order |
| --- | --- |
| PropertyStorage | `1 4 13 8`, `2 13 13 99` for construction, mixed storage, postfix, compound and replacement |
| PropertyHolder | `12 0` even though the right operand changes the receiver variable |
| PropertyContract | `set 10`, `get`, `next`, `set 17`, `get`, `17` through an abstract |
| PropertyInitializer | `read`, `next`, `store`, `read`, `read`, `9 5` with init and two conditional stores |
| PropertyReference | Three address requests, then `8` from the original struct |
| PropertySupplied | `2 A 2` after writing StringBuilder length and an element |
| IndexerOrder | Plain store reads holder, key 1, value 10, then sets. Compound reads holder, key 2, gets, evaluates 4, then sets 14. Postfix yields `14 15`. |
| IndexerOffset | Each access prints `offset` then `count` once. Compound gets and sets key 2. Final value is `8`. |
| IndexerReference | `address 1`, `address 2`, `address 3`, `21` |
| IndexerStruct | `9 12` through a stored struct with setter-only and getter-only overloads |
| IndexerContract | `8 10` after a postfix update through an abstract |

Seven previously refused samples now exit 0 with identical output on standard and staged. They are **Attributes**, **OptionalTypeParameters**, **OverloadedIndexers**, **Properties**, **PropertyInitializers**, **ReadonlyContexts** and **ShapeAbstracts**. Standard `AllFeaturesV2` on both revisions matched all 112,314 bytes of the checked-in baseline.

I ran the CLI with `run <project> --quiet --pipeline staged` on 51 existing programs, 39 facts probes and 119 individual sample projects at both revisions, with separate output directories and the [WaitReceiver fixture](../facts/CALLS.md) built. All 64 prior successes and `ConstructorThatThrows` (exit 134) kept byte-identical stdout, stderr and exit status. Of the other 144 projects, 9 now run and 16 get past a property or indexer refusal to another obstacle, including `OutOverwrite` reaching an output argument. The other 119 kept their diagnostic messages. In 118 cases all bytes matched. Only the source line in the `DefiniteAssignment` stack trace moved. Separately, whole staged `AllFeaturesV2` still reports `MIST0736` for a nested type on Program. The library `Testing` has no entry point.

Of the 64 prior successes, 58 matched standard byte for byte and six reproduced the [known order differences](../NOTES.md). The staged output in each case predates this change.

- L00, L03, L05 and L06 save the first tuple element before the second runs a conversion, text conversion, abstract property pattern or list pattern. Staged prints `read before` and standard prints `read after` for the affected lines.
- L01 constructs the first argument before evaluating the last. Its throwing initializer prevents `Bump`. Standard prints `bump ran` for default construction.
- L02 saves the borrowed reference, evaluates the getter in the next argument, then copies the object at transfer. Staged observes `N 1` and standard observes `N 0` for the pattern.

Other observations from the comparison follow.

- `CallNestedProperty` now prints `True`, `0` on both pipelines. A pattern reads the nested value by copy.
- `ArgumentIndexerRef` previously failed the staged check for passing a value. Standard refuses the CLR indexer signature with `MIST0626`. Staged uses a method, passes the key by reference, increments it before returning and prints `2`, `2`.
- `Primitives` gets past `Length` and encounters three C# constant overflow errors (`MIST0003`) for int and long maximum plus one and 65536 squared.
- `DefiniteAssignment` encounters the existing `CsArray` cast failure (`MIST0423`) in representation selection.
- `CompoundAssignment` reaches a refinement type test and `ExplicitClosingImplementations` reaches generic abstract conformance.

## Design and checks

1. **Did a stage have to decide language behavior? No.** [FlowAccessors](../../../../Source/Mist/ProgramAnalysis/Flow/FlowAccessors.cs) supplies accessor runs, backing slots and counted offsets. `MemberInheritance.Answers` supplies indexer fills from the existing conformance answer. `FlowPlace.ReceiverStorage` carries an address even with a following index. [FACTS](../FACTS.md) records the door. The old emitter and analysis rules have no edits.
2. **Did any rule depend on expression position or a surrounding construct? No.** `Destination` consumes a write's place and accessor use. `MemberRun.Follow` and `WriteOrder` settle receiver, index, old value and input. An address is saved as a reference temporary. Both replacement and ordinary stores use the same destination. Ordered named initializer entries consume their own writes on the constructed receiver. For `OverloadedIndexers`, C# tree construction initializes uninitialized pattern bindings to satisfy C# definite assignment across guards. This leaves the checked steps unchanged.
3. **Did it require forbidden infrastructure? No.** The [STAGES](../STAGES.md) searches returned only `using Mist.ProgramAnalysis.Content;` outside `Facts/` and no matches for old emitter namespaces or thread-static state. Accessor keys use member or setter declaration identity. No source-position table or mutable static was added.

`StagedProgram.Build` still sends every lowered body through `BodyCheck.Lower`. The static-place check now consults the same backing-storage marker as the instance check. Automatic forwarders are C# representations of signature-only members. Six hand-built Tier 2 cases in `FlowAccessorTests` and `AccessorTests` cover address versus setter, struct receiver and index identity, compound evaluation, postfix and replacement. The filtered ledger passed 271/271 in `TestResults/ledger/20261227-060409-2-i4zD4p`.

The unfiltered `tools/test-ledger/run.sh` run at `TestResults/ledger/20261227-060526-3-gEmUCB` built `Mist.slnx` with zero warnings and errors and passed all 39,707 tests, with an empty failures file. `dotnet format Mist.slnx --verify-no-changes` exited 0. I ran builds, tests, format and programs with `taskpolicy -a`. The only source edit after starting the comparison was explicit grouping of the two sides of an OR condition for IDE0048. The final build repeated the census byte for byte, the standard baseline, the 11 new programs and all nine newly runnable projects.

`git diff --numstat 8663bd457` over production code gives 412 additions and 136 deletions in the staged emitter, 61 additions and 2 deletions in analysis. That is **473 / 538 = 0.88 lines added per newly lowered statement** (0.77 emitter, 0.11 analysis), or 335 net lines / 538 = 0.62. Tests, programs and notes are excluded.
