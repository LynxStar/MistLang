# First wave of the staged emitter

The join adds **26 matching samples** and **2,723 lowered statements**.
The check accepted all 2,186 bodies that lowered. The staged and standard
pipelines agree on the stdout of every sample that both ran.

## What the measurements count

The [census](../CENSUS.md) visits closed bodies through stage 4 in the
composed `AllFeaturesV2` program. I rebuilt the common parent, each branch
head and the join with SDK 10.0.113. The queue grows as more bodies succeed.

| Compiler | Bodies lowered / reached | Statements lowered / reached |
| --- | ---: | ---: |
| Before `8663bd457` | 1,486 / 2,148 | 3,473 / 10,436 |
| [Arrays](arrays.md) `fb29b6ee5` | 1,623 / 2,228 | 4,248 / 10,701 |
| [Enums](enums.md) `dbd490061` | 1,592 / 2,226 | 3,903 / 10,520 |
| [Properties](properties.md) `bd1eaac10` | 1,638 / 2,266 | 4,011 / 10,629 |
| [Declarations](declarations.md) `5c781bd1d` | 1,654 / 2,347 | 3,829 / 10,935 |
| Joined `63b555ea4` | 2,186 / 2,680 | 6,196 / 11,601 |

Compared by owner, signature, origin and body size, 153 bodies containing
661 statements lower only in the join. Ten one-statement copies now share
their class base's body. A missing list layout hides `StandardList.Leaf.Drop`
and the arrays branch's `StandardList.Queue.Newest`. No previously lowered
body changed to refused. The joined census has 494 refused bodies, 30
declaration refusals, no check rejections and no crashes.

The [sample table](../SAMPLES.md) counts projects through the CLI.
On the original 115 standalone executables, matches rose from **16 to 42**.
The full scan includes four more direct children with no entry point
(`ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions`), the `Testing`
library and four manifests under `CSharpReferences` and `EfCoreMigrations`.
Across all **124** projects the result is **42 matches, 0 differences,
82 refusals, 0 C# compilation failures**. Of the refusals, 78 are
`MIST0736` and four are shared `MIST0108` diagnostics. Standard ran all
five tests in `Testing`. Staged stops at the supplied generic `Equal`.

The branches account for six new matches from arrays, two from enums,
seven from properties and nine from declarations. `ArrayBoundsFlowAnalysis`
needs the combined indexer and sequence work. `Primitives` also needs the
constant arithmetic fix below. Among remaining combinations,
`NestedScoping` passes its nested enums but reaches a type literal,
`ExplicitClosingImplementations` reaches a bodyless `Set_Label` on the
concrete receiver, and `Iterators` needs storage for the supplied enumerator.
The sample table lists each first refusal.

## Mixed programs

Each [program](../programs/) exits 0 with empty stderr on both pipelines.

| Program | What the result establishes | Stdout in order |
| --- | --- | --- |
| [JoinedEnumArray](../programs/JoinedEnumArray/Program.mist) | An untouched slot keeps the second member as its default between an indexed store and a from-end store. Iteration reads all three. | `Go`, `Wait`, `Stop` |
| [JoinedIndex](../programs/JoinedIndex/Program.mist) | A compound store through an inherited indexer changes the base array. The base reference and a computed property on the subclass see the update. | `12 15` |
| [JoinedNested](../programs/JoinedNested/Program.mist) | Two nested class instances in an array have independent automatic properties of a nested enum type. One keeps its default. | `Ready Busy` |

## Differences between pipelines

I compared exit status, stdout and stderr for the 90 original spike and
facts projects against the common parent. All 48 successful runs and the
intentional throw stayed identical, as did 34 refusals including all eight
under `programs/`. Four facts probes now run. The other three advance
past wave constructs to the same first messages seen on their respective
branches. I also compared the 32 new branch programs, 24 new sample matches
and four newly running facts probes with their source heads. All 60 kept
their output. The original 16 sample matches also stayed identical.

The following table covers every output difference for running projects.
The six order cases and the throwing constructor are described in
[NOTES.md](../NOTES.md). Only the affected lines are shown.

| Program | Standard | Staged | Classification |
| --- | --- | --- | --- |
| L00 | Conversion reads `after` | Conversion reads `before` | Expected, tuple input saved first |
| L01 | `bump ran` then `threw: True` for default construction | Only `threw: True` | Expected, first initializer throws |
| L02 | Property pattern reads `N 0, matched True` | `N 1, matched True` | Expected, copy at transfer |
| L03 | Interpolation and concatenation read `after` | Both read `before` | Expected, tuple input saved before formatting |
| L05 | Tuple over abstract reads `after` | Reads `before` | Expected, input saved before the getter |
| L06 | List pattern reads `after` | Reads `before` | Expected, input saved before Count |
| ConstructorThatThrows | Ends at `Handle(60) opened`, exit 134 | Adds `Handle(60).Drop() called`, exit 134 | Expected, constructor unwinds its field |
| ArgumentIndexerRef | Empty stdout, `MIST0626` | `2`, `2` | Expected, staged only on properties and the join |
| JoinedEnumArray | `Go`, `Wait`, `Stop` | Initially `Go`, `Stop`, `Stop` | Fixed, use the declared enum default in the allocation fill |
| JoinedNested | `Ready Busy` | Initially `MIST0736` for nested enum State | Fixed, give non-generic nested enums the same naming and access rules as other nested types |
| Primitives | `constant wrap: -2147483648 44 -9223372036854775808 0` | Empty stdout and three `MIST0003` errors on properties and the first merge | Fixed, all stdout now matches |

The three C# errors on `bd1eaac10` and `27a2959d1` said “The operation
overflows at compile time in checked mode”. The operands were Int32 maximum
plus one, Int64 maximum plus one and 65,536 squared. The staged tree marks
integer addition, subtraction and multiplication for `unchecked` printing,
following [standard library requirement 3.4](../../../../specs/standard-library/requirements.md).
Wide stack sizes still use a checked cast.

### Other probe refusals

Of 125 spike and facts projects, 87 ran successfully on staged, one threw
as expected and 37 were refused. Sixteen have identical diagnostics on both
pipelines. The other 21 refusals below are already present on the common
parent or on a named branch. Staged stdout is empty in each case.
The [sample table](../SAMPLES.md) separately identifies the unsupported
sample projects and gives their diagnostics.

| Already on | Program | Standard result | Staged obstacle |
| --- | --- | --- | --- |
| Declarations | AbstractAfterRebind | Empty stdout, runtime binder failure, exit 134 | Generic closed with unknown |
| Base | ArgumentContextPackSuffix | `0` | With block |
| Base | ArgumentFrozenPackSuffix | `5` | Spread, variadic or defaulted arguments |
| Base | ArgumentPackControl | `0`, `1`, `2` | Spread, variadic or defaulted arguments |
| Base | ArgumentRefReturnPack | Empty stdout, `MIST0003` on ref assignment | Ref rebind |
| Base | CallWaitingConstructor | `7` | Supplied generic list |
| Declarations | CallWaitingExtension | Empty stdout, `MIST0627` | Local function call |
| Base | CallWaitingPattern | Empty stdout, `MIST0627` | Local function call |
| Properties | OutOverwrite | `9` | Output argument |
| Base | PackRefTail | `9` | Local function statement |
| Base | RefRebind | `1 9` | Ref rebind |
| Base | ReturnedAfterRebind | `9` | Ref rebind |
| Base | ReturnedPackTail | `9` | Spread, variadic or defaulted arguments |
| Base | CopyOfNestedOwned | `rpm 5` | Copy with nontrivial storage |
| Base | ReadLentOptional | `spun: 11`, `after: 11` | Loan of optional owned struct |
| Base | ReadLentSlot | `slot: 1111` | Reference parameter on Spin |
| Base | ReadReferenceSlot | `slot: 1111` | Reference parameter on Change |
| Base | ReadSelfCaptured | `captured: 55` | Capture of struct receiver storage |
| Base | StructMemberThatWaits | Slow runs for 5, 7, 3 then `left=5 right=0 mine=3` | Struct receiver across wait |
| Base | WaitInGetter | `current=4` | Wait in getter |
| Base | WaitingFunctionToSuppliedCode | Slow runs for 5 then 4, prints each result and `done` | Waiting function passed to supplied For |

## Cost across the wave

Physical lines include the last line without a newline. Additions and
deletions use `git diff --numstat 8663bd457 63b555ea4` over production C#
under `Source/Mist/Backends/CSharpTranspiler/Staged` and
`Source/Mist/ProgramAnalysis`. Tests, programs and documents are excluded.

| Directory | Before | Joined | Added | Deleted | Net |
| --- | ---: | ---: | ---: | ---: | ---: |
| Staged | 10,405 | 12,175 | 2,125 | 355 | 1,770 |
| ProgramAnalysis | 85,895 | 86,278 | 418 | 35 | 383 |
| Total | 96,300 | 98,453 | 2,543 | 390 | 2,153 |

**2,543 / 2,723 = 0.93 added lines per newly lowered statement**.
Net growth is 0.79 lines per statement.

## Ten largest remaining obstacles by statement count

Each row counts whole bodies once per recorded construct. Rows overlap.

| Construct | Bodies | Statements |
| --- | ---: | ---: |
| Generic construction | 61 | 1,042 |
| Unknown type | 36 | 893 |
| Type test through a union, refinement or dependent captures | 22 | 596 |
| With block | 23 | 532 |
| Type test from unknown to a closed class | 14 | 445 |
| Built-in operator over a non-primitive | 6 | 444 |
| Spread, variadic or defaulted arguments | 17 | 438 |
| Closed struct to closed struct conversion | 16 | 379 |
| Result construction | 60 | 371 |
| Function reference without a matching static signature | 5 | 312 |

## Merge resolutions

The arrays merge `87d7ece70` was clean. Each row below covers one
conflicting region in the next three merges. Paths are relative to
`Staged/` unless marked otherwise.

| Merge | File | Resolution |
| --- | --- | --- |
| Enums `44e227240` | `Data/TypeClasses.cs` | Retain recursive sequence admission and admit enum values as elements. |
| Enums | `Printing/SourcePrinter.cs` | Combine explicit layouts, flags and readonly modifiers with the two-word ref struct spelling. |
| Enums | `Steps/BodyLowering.Statements.cs` | Move the flag case to the arrays branch's iteration dispatcher, which also handles binding conversions and member iteration. |
| Enums | `Storage/TypeLayout.cs` | Distinguish ref structs before regular structs and use the native or wrapped enum layout. |
| Properties `c60eafa00` | `Data/MemberBody.cs` | Use the full accessor factory in place of standalone getters. Share the initializer helper between fields and enum members. |
| Properties | `Requests/AnalysisHandoff.cs` | Keep the sequence types on the request and use the shared unit type needed by setters. |
| Properties | `Tree/TreeBuilder.Declarations.cs` | Emit automatic accessors over backing fields. Fields already carry enum defaults, so the signature needs no second default. |
| Declarations `27a2959d1` | `Data/MemberBody.cs` | Keep the enum initializer and carry the extension block on the full accessor factory's generated method. |
| Declarations | `Data/MemberTable.cs` | Collect getters and setters once, flatten only struct bases and defer generic bindings until their arguments are known. |
| Declarations | `Declarations/CensusRoots.cs` (slots) | Queue non-static, non-generic method roots and every supported accessor with the setter unit type. |
| Declarations | `Declarations/CensusRoots.cs` (obstacles) | Remove the blanket class-inheritance refusal because the queue now resolves base layouts. |
| Declarations | `Declarations/CloseDeclarations.cs` (reach) | Keep both enum initializer reach and generic slot implementation reach. |
| Declarations | `Declarations/CloseDeclarations.cs` (table) | Build slots and contracts on the closed abstract with the full accessor list. |
| Declarations | `Facts/InheritedMembers.cs` | Bind both sides of each property or indexer through the closed contract and declaring receiver. |
| Declarations | `Printing/SourcePrinter.cs` | Keep the enum branch's broader modifier handling and the shared ref struct spelling. |
| Declarations | `StagedProgram.cs` | Pass the unit type into closure and include extension carriers among roots. |
| Declarations | `Steps/BodyLowering.Calls.cs` | Keep the supplied AsSpan projection and dispatch Mist extension calls separately. |
| Declarations | `Steps/BodyLowering.Expressions.cs` | Preserve ranges, from-end indices and extension getters. |
| Declarations | `Steps/BodyLowering.Operators.cs` | Keep clone storage copying. Ordinary index reads use the full accessor path, which preserves addresses. |
| Declarations | `Steps/BodyLowering.Writes.cs` (imports) | Include both member and type vocabulary for operators and flags. |
| Declarations | `Steps/BodyLowering.Writes.cs` (updates) | Accept flag bitwise updates and selected declared operators before primitive checks. |
| Declarations | `Steps/BodyLowering.cs` | Treat extension members and enum initializers as valid hosts without a declaring class. |
| Declarations | `Storage/Representation.cs` | Keep supplied names intact and allocate distinct names for qualified and backed accessors. |
| Declarations | `Storage/TypeLayout.cs` | Use one ref struct case and retain the enum branch's native and wrapper choices. |
| Declarations | `Tree/TreeBuilder.cs` (imports) | Keep the model and accessibility imports. |
| Declarations | `Tree/TreeBuilder.cs` (files) | Route enums to their own tree and use copy-aware field access on member types. |
| Declarations | `Tree/TreeBuilder.cs` (allocation) | Preserve checked stack sizing and constructor-free clone allocation as separate operations. |
| Declarations | `ProgramAnalysis/MemberInheritance.cs` | Apply the contract substitution to indexers and recurse through closed ancestors. |
| Declarations | `FACTS.md` (P01–P03) | Document the declaring receiver and closing for methods, properties and indexers. |
| Declarations | `FACTS.md` (P23) | Keep both view widening and the clone conversion answer. |

## Verification

I ran builds, CLI comparisons, formatting and tests under `taskpolicy -a`
with .NET SDK 10.0.113 on macOS. The runs used
`DOTNET_USE_POLLING_FILE_WATCHER=1`. The [receiver fixture](../facts/CALLS.md)
was built before the facts probes.

* Standard `AllFeaturesV2` exited 0 with empty stderr and matched all
  112,314 bytes of `samples/__baselines__/AllFeaturesV2.out`.
* `StagedProgram.Build` supplies `BodyCheck.Lower` as the body callback
  for both modes. The final build reproduced the joined census byte for
  byte and reran the three mixed projects and `Primitives` successfully.
* The [boundary searches](../STAGES.md#the-facts-interface) found only
  26 imports of `Mist.ProgramAnalysis.Content` outside `Facts/` and no
  old-emitter namespace or thread-static references. The standard emitter,
  its lowering and the diagnostic rule files have no diff.
* `dotnet build Mist.slnx` finished with zero warnings and errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with no output
  after removal of one unused import from the iteration merge.
* The unfiltered `dotnet test Mist.slnx` ledger at
  `TestResults/ledger/20261227-104523-1-lhpRgz` reports **39,735 passed**
  in four assemblies with an empty failure file. It includes the branches'
  Tier 1 storage, declaration and semantics tests, Tier 2 flow and
  accessor tests, and the Tier 6 baseline.
