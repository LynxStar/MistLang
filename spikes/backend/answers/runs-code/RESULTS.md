# One shared answer for "can evaluating this run code": results

Task MIST-4567, branch `spike/backend-answer-runs-code`. Base `dd1abf332` (main at `4cccd11ff` plus the probe programs). The code is at `ce46c59d4`; the branch head is the commit that adds this file. Built with .NET SDK 10.0.113 on macOS arm64.

## Outcome

All six programs print the expected output. The fix is one answer, `Evaluations` in Stage 5, which nine routines now call in place of their own lists. It needed no new language rule, diagnostic or compiler stage.

- **Cost outside the six programs:** one emitted line in `samples/AllFeaturesV2/out` and one existing test expectation.
- **Not everything moved.** A survey of the backend found 61 more routines near this question. 21 of them now reach the shared answer through a routine that moved. The other 40 are left, each with its reason below.
- **Checks:** `dotnet build Mist.slnx` 0 warnings, `dotnet format Mist.slnx --verify-no-changes` clean, `dotnet test` 39,332 passed and 0 failed, `AllFeaturesV2` prints its baseline.

## What each program printed

All six reproduced on this base before any change, so none was already correct.

| Program | Before (`dd1abf332`) | After (`ce46c59d4`) |
|---|---|---|
| `L00` | method call `read before`, conversion `read after` | both `read before` |
| `L01` | `default(Counter)`: `bump ran`, then `threw: True` | `threw: True` with no `bump ran`, as for `new Counter()` |
| `L02` | property read `N 1`, property pattern `N 0` | both `N 1` |
| `L03` | `ToString` call `read before`, interpolation and `+` `read after` | all three `read before` |
| `L05` | tuple over class `read before`, tuple over abstract `read after` | both `read before`; both plain switches still `one, reads 1` |
| `L06` | `Count` read `read before`, list pattern `read after` | both `read before` |

The other 32 programs under `spikes/backend/probes/` print the same on both compilers.

## The shared answer

`Source/Mist/ProgramAnalysis/Flow/Evaluations.cs` (200 lines) holds one table with a row for every node kind. A row says what evaluating that one node does by itself:

| Answer | Meaning | Examples |
|---|---|---|
| `Fixed` | The same value whenever it is evaluated. | a literal, a type, a lambda, a `default` that runs nothing |
| `Named` | A local or `this`: the same until that name is written. | `x`, `this` |
| `Computed` | Reads storage or combines its parts, and runs nothing. | a field read, a tuple literal, a supplied operator |
| `Runs` | Enters a body the program can observe. | a call, a getter that does not own its storage, a declared operator or conversion |

The two questions in the brief are read from that one table:

- **Can evaluating this run code?** `Evaluations.RunsCode(node)` is true for `Runs`. `RunsCodeWithin(root)` asks it of every node beneath.
- **Does the value stay the same if read later?** `Evaluations.StaysTheSame(expression)` is true for `Fixed` and `Named`. `IsFixed` is true for `Fixed` alone. Both keep the integer-constant rule the emitter already had.

It names no C# and uses no emitter class. Stage 4 and Stage 5 do not depend on the backend: the file sits in Stage 5 and the backend calls it.

### The rows that close the six programs

| Program | Row | What decides it |
|---|---|---|
| `L00` | `CastExpression`, `ImplicitConversionExpression` | The conversion operator is not supplied by the language, or the choice is left to run time. |
| `L01` | `DefaultExpression` | `StatementExits.DefaultLeaves`, Stage 5's existing answer for whether building a default can throw. |
| `L02` | `IsPatternExpression`, `SwitchExpression` | Any node of their patterns runs code. A test and a switch answer for their patterns, because a pattern is matched within their step. |
| `L03` | `InterpolatedStringExpression`, `BinaryExpression`, `CompoundAssignmentExpression` | `FormattingCallbacks.Sites` gives the formatted values. One runs code unless `PurityJudge.FormatsByType` holds and no Mist `ToString` answers it. |
| `L05` | `PropertySubpattern` and every property read | A getter runs code unless the property owns its storage (`StableMembers.OwnsItsStorage`). An abstract type's `get;` does not own storage. |
| `L06` | `ListPattern` | `PatternCalls.Of` gives the count, the indexer and the slice. Any of them that the language does not supply runs code. |

Everything in the right-hand column except the table itself already existed in Stage 5. Two members became `internal` so the table can call them: `StatementExits.DefaultLeaves` and `StableMembers.OwnsItsStorage`.

### How a new kind is forced to decide

- A kind with no row makes `Evaluations.Of` throw. There is no default arm.
- `EvaluationsTests.EveryKindTheWalkerVisitsHasARowAndNothingElseDoes` (Tier 1) fails unless the table's kinds equal `BodyWalker.Kinds`.
- `BodyWalkerCoverageTest` already fails when a new model node kind has no `BodyWalker` row. So a new expression or pattern kind fails two Tier 1 tests until someone chooses its answer.

## Routines that answered the question

Line numbers are at the base, `dd1abf332`. Paths are under `Source/Mist/Backends/CSharpTranspiler/` unless they start with `Source/`.

### Now call the shared answer

| Routine | File and line | Before | Now |
|---|---|---|---|
| `UnitHoisting.RunsCode` | `Emitter/UnitHoisting.EmptySpreads.cs:86` | Private list of nine forms. | **Deleted.** Its one caller, `ChangesLater` (`:73`), calls `Evaluations.RunsCode`. |
| `UnitHoisting.HasOperandEffect` | `Emitter/UnitHoisting.ArgumentClones.cs:183` | Private list of fourteen forms. | `Evaluations.RunsCode`, or a store from `UnseenWrites.Stores`. It still skips the inserted copy itself: see "Left as they are". |
| `UnitHoisting.MayStore` | `Emitter/UnitHoisting.PlaceOperands.cs:87` | Private list of fourteen forms. | `Evaluations.RunsCode`, or a store from `UnseenWrites.Stores`. |
| `UnitHoisting.IsStable` | `Emitter/UnitHoisting.cs:281` | Private list of eleven forms. | `Evaluations.StaysTheSame`. |
| `BodyEmitter.RunsGetter` | `Emitter/BodyEmitter.SlotSubpatterns.cs:85` | `Getter.IsAuto: false`. | `Evaluations.Runs(property)`. It keeps its own condition that the property is not static. |
| `BodyEmitter.RunsGetterWithin` | `Emitter/BodyEmitter.OrderedReads.cs:31` | A list pattern counted whenever it read a count. | `Evaluations.RunsCode(list)`. Its property arm goes through `RunsGetter`. |
| `BodyEmitter.ReadsAfterTest` | `Emitter/BodyEmitter.OrderedReads.cs:84` | The same count check, written again at `:107`. | `Evaluations.RunsCode`. |
| `BodyEmitter.EvaluatesNothing` | `Emitter/BodyEmitter.BoundCalls.cs:241` | Private list of five forms. | `Evaluations.IsFixed`. |
| `StatementExits.RunsCode(Pattern)` | `Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:57` | Stage 5's own list of three pattern forms. | **Deleted.** `OnlyCombines` (`:39`) calls `Evaluations.RunsCode` for a test and a switch. |

Two private lists are gone and seven routines keep their name with the list replaced by a call. No form was added to any list.

### On the shared answer through one of those

These 21 are unchanged in text. Each gets its answer from a routine in the table above.

| Through | Routines |
|---|---|
| `ChangesLater` | `OnlyNamesPlace` (`Emitter/UnitHoisting.ReturnedLocations.cs:45`), the tuple scrutinee copy (`Emitter/BodyEmitter.TupleScrutinees.cs:20`) |
| `HasOperandEffect` | both `ArgumentCloneBoundary` overloads (`Emitter/UnitHoisting.ArgumentClones.cs:96`, `:107`) |
| `MayStore` | `PlaceDeferral` (`Emitter/UnitHoisting.PlaceOperands.cs:37`), `DefersOnItsPath` (`:68`, `:73`) |
| `IsStable` | `RunsAhead` (`Emitter/UnitHoisting.EmptySpreads.cs:15`), `RunsInline` (`:20`), `RunsEmptySpread` (`:38`), `Planner.Spills` (`Emitter/UnitHoisting.cs:775`), `Binds` (`Emitter/BodyEmitter.CaptureSequence.cs:249`) |
| `RunsGetter` | `WaitsForTest` (`Emitter/BodyEmitter.OrderedReads.cs:26`), `RunsGetterBesideInstanceSlot` (`Emitter/BodyEmitter.SlotSubpatterns.cs:80`), `RunsStructGetterBesideSlot` (`:62`), `DisplacedStructClauses` (`:90`), `WritesTestedCopy` (`Emitter/BodyEmitter.ObservedArms.cs:126`), `NarrowedWrites` (`:105`), the property arm of `MemberReads` (`:67`) |
| `EvaluatesNothing` | `BindableArgumentParts` (`Emitter/BodyEmitter.BoundCalls.cs:230`), `EmitHiddenCallee` (`Emitter/BodyEmitter.HiddenSlots.cs:47`) |

### Left as they are

None of these was changed. The first two are the ones most likely to matter.

| Routine | File and line | Why it was left |
|---|---|---|
| The inserted copy in `HasOperandEffect` | `Emitter/UnitHoisting.ArgumentClones.cs:183` | The table says a copy runs the type's `Clone`. This routine orders inserted copies after the code the program wrote, so it must not count the copy itself. That is the caller's rule, stated by `ArgumentCloneSequencingTests`, and it stays as one condition there. |
| The list arm of `MemberReads` | `Emitter/BodyEmitter.ObservedArms.cs:67` | It marks every list count as running code. Its answer decides which reads a switch shares between arms, not only their order. Changing it for supplied counts was not tried. |
| `PlaceReads.Run` | `Lowering/PlaceReads.cs:120` | It answers which bodies a node enters, so that `MayChange` (`:45`) can follow them. That is a list of members, not yes or no. It has the same shape of list with an empty default. |
| `StructWrites.Run`, `Tested`, `Lends`, `ByGetter` | `Lowering/StructWrites.cs:114`, `:131`, `:141`, `:22` | The same: which members run on one tracked receiver. |
| `AsyncReceiverWrites.Of` and its nested walk | `Lowering/AsyncReceiverWrites.cs:21` | The same, for an async struct receiver. |
| `UnitHoisting.NamesPlace` | `Emitter/UnitHoisting.ReturnedLocations.cs:86` | It asks whether an expression is a chain of names, fields and elements that C# can look up twice. A field read qualifies, which the "stays the same" answer refuses. |
| `ConstructionLowering.ReadsAgain`, `ReadsStorage` | `Lowering/ConstructionLowering.MarkedSources.cs:51`, `:66` | The same question as `NamesPlace`, and it also looks inside a getter body and admits deferred LINQ calls. |
| `BodyEmitter.IsPlainRead`, `InstanceSlotReads.IsPlainRead` | `Emitter/BodyEmitter.SlotValues.cs:602`, `Lowering/InstanceSlotReads.cs:56` | Whether an expression is a local, a field or `this`, which C# may write twice. About 30 call sites decide temporaries from it. |
| `BodyEmitter.Evaluates(SlotCapture)` | `Emitter/BodyEmitter.CaptureLocals.cs:232` | Built on `IsPlainRead`: it counts a literal as evaluating. |
| `HasStableReceiverLocation`, `FixedCompoundStorage`, `BoundParts`, `LocationParts`, `ReplaysWhole` | `Emitter/BodyEmitter.BoundCalls.cs:207`, `Emitter/BodyEmitter.CompoundAssignment.cs:123`, `:284`, `Emitter/BodyEmitter.FlagChanges.cs:82`, `Emitter/BodyEmitter.BaseReach.cs:143` | Whether a C# location can be named again. They are about locations, not values. |
| `ReadsCopyableValue` | `Emitter/UnitHoisting.ArgumentClones.cs:134` | Whether an operand reads storage of a copyable type. The type matters, not the code run. |
| `MayChange`, `MayBeWrittenElsewhere`, `Writes`, `MayExposeLocation`, `ReadsCompoundFirst` | `Emitter/UnitHoisting.EmptySpreads.cs:55`, `:93`, `:104`, `Emitter/UnitHoisting.cs:110`, `Emitter/UnitHoisting.PlaceOperands.cs:99` | Who can write one given local. They take a local and a body, and they pair with `Named` in the table. |
| The scrutinee check in `Chooses` | `Emitter/UnitHoisting.PlaceOperands.cs:157` | Whether a scrutinee may be read twice: a literal or a local that is unguarded and not owned. Ownership decides it. |
| `ObservesMember` | `Emitter/BodyEmitter.SwitchLocations.cs:315` | Whether a pattern reads any member. A field counts, so the question is not about code. |
| `SharedReads.IsRepeatable` | `Emitter/BodyEmitter.SharedReads.cs:426` | Which member reads a switch may share. |
| `RunsInPlace` | `Emitter/BodyEmitter.CaptureSequence.cs:271` | Whether a receiver is a location returned by a call. |
| `IsCSharpConstant`, `ChainGuards.IsConstant`, `IsConstant`, `IsConstantOrLocal`, `IsSettled`, `WritesNatively` | `Emitter/BodyEmitter.PatternReceivers.cs:49`, `Lowering/ChainGuards.Outside.cs:143`, `Emitter/BodyEmitter.FlagChanges.cs:136`, `Emitter/BodyEmitter.Flags.cs:48`, `Emitter/BodyEmitter.FlagChanges.cs:125`, `:107` | What C# accepts as a constant, and what a flags operation may write twice. These are facts about C#. |
| The initializer check in `ReadonlyConstruction.For` | `Emitter/ReadonlyConstruction.cs:36` | Whether an initializer reads `this`. |
| `ChainGuards.MayThrow`, `ChainOperands.EndedBy`, `MayAbandon` | `Lowering/ChainGuards.cs:174`, `Emitter/ChainOperands.cs:110`, `:124` | Whether an operand can throw, from Stage 5's `LocalLifetimes.ArgumentMayThrow`. |
| The chain argument check in `AsyncConstructorEmitter` | `Emitter/AsyncConstructorEmitter.cs:206` | A refusal: a chain argument must be a local or a literal. |

Two Stage 5 routines sit beside the shared answer and were not touched: `StatementExits.Leaves` (`Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:74`) and `LocalLifetimes.MayThrow` (`Source/Mist/ProgramAnalysis/Flow/LocalLifetimes.cs:904`). They ask whether evaluation can throw. Both end in a default arm, so a new kind falls through them today.

## Size of the change

| | Files | Added | Removed |
|---|---|---|---|
| Source | 10 | 216 | 54 |
| Tests | 3 | 342 | 3 |

- **Source:** 200 of the added lines are the new file. The other nine files lose 38 lines net.
- **New tests:** `EvaluationsTests` (Tier 1, 21 cases) holds each decision on nodes built by hand. `RunCodeSequencingTests` (Tier 2, 10 cases) holds the emitter's use of the answer for each program, on the plan and on `ChangesLater`. No new test compiles a program. All 10 Tier 2 cases were also run against the base emitter: see "Checks run".
- **Existing tests with a changed expectation: 1.** `LaterSlotCallEmissionTests.OptionalDefaultKeepsItsTypeBeforeTheCarrier` expected `string? __e1 = null;` ahead of a slot-routed call. An optional `default` that runs nothing is now `Fixed`, so it stays in the call as `null`, exactly as the absent literal already did in `LambdaAndNullArgumentsKeepTheirTargetInTheCall`. The test is renamed `OptionalDefaultKeepsItsTargetInTheCall` and expects that form.

## Emitted C# that differs

| Where | Before and after |
|---|---|
| `samples/AllFeaturesV2/out` (248 files, 78,591 lines) | **1 line differs** once temporary numbers are ignored. Without ignoring them, 257 lines in 12 files differ, all but that one by the number in a `__eN` name. |
| The six programs | Only the lines that fix them: a copy of the earlier operand (`L00`, `L03`, `L05`, `L06`), a temporary for the default (`L01`), a temporary for the test (`L02`). |
| The other 32 probe programs | Output unchanged. Their emitted C# was not compared. |
| `book/snippets` (495 pairs) | All compile. 5 emitted `.cs` tabs differ from the committed ones, and they differ identically on the base compiler, so not from this change. |

The one `AllFeaturesV2` line is in `RuntimeDependentValues/ClosingRoutedCalls.cs`. A `((string?)(null)) switch { var __e3 => ... }` wrapper around a slot-routed call is gone and `null` is written in the call. It is the same change as the test above.

## Checks run

All on `ce46c59d4` except the last row.

| Check | Result |
|---|---|
| `dotnet build Mist.slnx --no-incremental` | 0 warnings, 0 errors |
| `dotnet format Mist.slnx --verify-no-changes` | exit 0 |
| `dotnet test Mist.slnx` through `tools/test-ledger/run.sh` | 39,332 passed, 0 failed (`Mist.Tests` 38,020; ledger `TestResults/ledger/20261226-105627-4-E6EojE`) |
| `samples/AllFeaturesV2` | prints `samples/__baselines__/AllFeaturesV2.out` byte for byte |
| The six programs | expected output, table above |
| `RunCodeSequencingTests` against the base emitter (`dd1abf332`, scratch checkout) | 6 of 10 fail, one for each behaviour the change fixes. The 4 that pass are the three controls and the getter with a body in a pattern, which the old list already counted. |

One full run before the test expectation was updated had that one failure and no other.

## What changed besides the six programs

Nothing was found that got worse. These are the places where a routine's answer is now different from its old list, so they are where a regression would come from. None changed a line of `AllFeaturesV2` except the one above.

- **`HasOperandEffect` counts less and more.** It no longer counts a property, indexer or operator the language supplies, such as `list.Count` or `a + b` on integers. It now counts patterns that run getters, formatting, a `default` that can throw, an `async` block and an assignment that drops an owned value.
- **`MayStore` counts more.** It already ignored supplied members. It now counts the same additions, and an inserted copy whose type has a `Clone`.
- **`RunsGetter` changes in both directions.** An abstract `get;` and an auto getter beside a written setter now count. A getter the language supplies no longer counts.
- **`IsStable`.** A `default` whose construction can throw is no longer stable. That includes `default(T)` for a type parameter, which is now stored in a temporary when its call is sequenced. A namespace name is now stable.
- **`EvaluatesNothing`.** A type name, a `default` that runs nothing and a function named without a receiver are no longer bound ahead of a slot-routed call.
- **Stage 5's `OnlyCombines`.** A test or a switch whose patterns read only fields, storage-owning auto properties or supplied members now counts as only combining. Before, any property in a pattern counted as code. No Stage 5 test changed.

## Limits of what was checked

- **Evidence is the six programs, the 32 other probes, `AllFeaturesV2`, the test suite and the book snippets.** No other program was written to look for a regression in the behaviour changes listed above.
- **Compile time was not measured.** The formatting row builds a `FormattingCallbacks` each time it is asked.
- **Rows that are known to be incomplete:**
  - A static initializer started by the first read of a static field is not counted. No list counted it before.
  - `==` with no declared operator on tuples or anonymous values may run the element types' comparisons. The row says `Computed`, as every old list did.
  - Formatting a value typed as a Mist class counts as running code only when that class or an ancestor answers `object.ToString`. A descendant's `ToString` reached through a base-typed value is not seen.
  - Every call and every `new` is `Runs`, including calls the language supplies. This matches the old lists.
- **The 40 routines left** still hold their own lists. Three of them (`PlaceReads.Run`, `StructWrites.Run` and `AsyncReceiverWrites`) list the same node kinds to answer "which member runs", as Stage 5's `CalledMember.Of` and `FormattingCallbacks.Uses` do. One table that returned the members would serve them and this answer together. That was not attempted.
- **The survey of routines was done by reading and searching, not by a tool.** A routine that answers the question inline under an unrelated name could have been missed.

## Found in passing

- **Book snippet tabs are stale on main.** `dotnet run --project tools/SnippetEmitter -- book/snippets` at `dd1abf332` rewrites 5 `.cs` tabs: `advanced/drop-semantics/synthetic-drop.cs` and four under `type-system/` (`generic-constraints/abstract-struct-constraints.cs`, `generics/structs.cs`, `stampability/declaration-guarantee.cs`, `stampability/inferred-construction.cs`).
- **`MemberReads` marks every list count as running code** (`Emitter/BodyEmitter.ObservedArms.cs:74`), including a `[..]` pattern that reads none. Not examined further.

## Not done

- Moving the routines listed under "Left as they are".
- Making Stage 5's `Leaves` and `MayThrow` total in the same way.
- Comparing the emitted C# of the other 32 probe programs.
