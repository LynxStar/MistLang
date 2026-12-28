# Step 5 arguments

MIST-4643 compares `7a04dffd` with the compiler at `aaf229e91`.
The source row in [ArgumentInput](../../../../Source/Mist/ProgramAnalysis/Content/ArgumentInput.cs)
answers which formal receives a supplied argument. Flow projects this row into
zero or more closed inputs. Rules can read the same source content before a
graph exists. There is one call to `ValuePack.SlotOf` in ProgramAnalysis.

## Measurements

| Measure | Before | After |
|---|---:|---:|
| Functions deriving a pairing outside Content and Flow | 49 | 2 |
| ProgramAnalysis C# files | 501 | 502 |
| ProgramAnalysis C# lines | 87,236 | 87,291 |
| All tracked lines under ProgramAnalysis, including both instruction files | 87,314 | 87,369 |

Counts include the last line of each file even without a newline. The function
count includes direct slot lookups, positional indexing, reverse substitution,
fixed pairs and generated index or slice inputs. Each named function counts
once, including local functions. Lambdas count with their enclosing function.
A caller of an existing pairing, a comparison of two signatures and a lookup
by an already bound ordinal do not derive a pairing. The inventory below names
the functions counted, including the old location of AT under Rules.
A dash marks readers outside the count.

## Readers

IDs and source links are in the [current inventory](../facts/ARGUMENTS.md#inventory).
The last column names the source content or its projection. Only UW and RT
still derive any pairing locally.

| ID | Reader | Functions counted before | Reads now |
|---|---|---|---|
| FF | `FactFlow` | `WrittenArguments` | MayWrite and slot-borrow location |
| BH | `BodyHolders` | `Places`, `Passed` | SuppliesPlace and Writable |
| UW | `UnseenWrites` | `ByRef`, `AddByRef` | Writable for AddByRef, positional ByRef for PackRefTail |
| AV | `AbstractArgumentValues` | `MarkReferences` | Exposed |
| EF | `EscapeAnalyzer.Frames` | `JudgeLent` | WritableReference |
| CA | `ContextAnalyzer` | `JudgeArguments` | Of and the declared modifier |
| UT | `UsesTable.Calling` | `Arguments` | Bind, WrittenRef, In and PackSize |
| UI | `UsesTable.Calls` | `Indexing`, `Initializing` | IndexParameter and UT for Add |
| US | `UsesTable.Stores` | `Setting` | IndexArguments from UI |
| UL | `UsesTable.Calling` | `CallOf` | Bound Ordinal for returned loans |
| UE | `UsesTable.RetainedElements` | `RequireStorage` | For by ordinal for empty storage |
| CT | `CallArguments` | `ParameterAt` | Bind for transfer descriptors |
| HC | `CalledMember` | `Handed`, `Indexing` | DeclaredBy, CanWrite and IndexParameter |
| AT | `ArgumentTargets` | `Of` | ArgumentTargets in Content, using Slot and Collected |
| VT | `ValueTargets` | `Arguments` | AT targets and In for the abstract declaration |
| AC | `ArgumentClosings` | `Of` | Bind, IsOutput and AT targets |
| AS | `RefinementAnalyzer.Facts` | `Reading.Of` | Sibling for both values and expressions |
| AI | `RefinementAnalyzer.Sites` | `NeedIndex` | SingleIndex and the bound target |
| AG | `RefinementAnalyzer` | `NeedSliceArguments`, `NeedPosition` | SliceParameters and IndexParameter |
| SR | `StrayRefAnalyzer` | `Of` | WrittenRef and Formal |
| UR | `RefArguments` | `Unwritten` | Of with non-null WrittenRef |
| SB | `SlotBorrowArguments` | `Sites` | Of and In for slot identity |
| PA | `PositionAnalyzer` | `JudgeArguments` | Writable, LendsOriginal and Ordinal |
| PI | `PackedInheritedBodies` | `arguments` | Bind and the readonly temporary check |
| U | `UnknownViewPlaces` | `Lent` | PassesLocation |
| LV | `LentValues` | – | LendsStorage and the formal |
| VN | `ValueNames` | `Handed`, `Filled` | Ordinal and IsOutput |
| PT | `PassedTasks` | – | At on the source declaration |
| TH | `TaskHolders` | – | Of and ref direction |
| RH | `RelevantHandoffs` | – | Of and the task judgment at Index |
| FS | `FrameScopes` | `Lent` | Bind and the scoped modifier |
| RD | `RefLocalScopes` | `LentDepth`, `IndexDepth`, `LendsGetterRead` | Bind and SingleIndex for lent depth |
| RT | `ReturnedStorage` | `Argument` | For by identity for returned refs, positional FieldArgument for ReturnedPackTail |
| OR | `Origins.Referents` | `Lent` | Bind and the ref flag |
| OS | `OriginSurvey` | `MarkByRef`, `MarkHanded` | Ref flag and RetainsOrLeases |
| PL | `PurityJudge.Calls` | `JudgeLends` | Frozen modifier and ReadsWholeCollection |
| PE | `PurityJudge.Exits` | `MovesThroughArguments` | Of and retained tasks at Index |
| LL | `LocalLifetimes.Changes` | – | At and Lends |
| FE | `FieldEffects` | `Writes`, `Keeps` | At for Add and Bind for other calls |
| IA | `InstanceArrays` | `ParameterAt`, `Lent` | Formal and PassesLocation |
| HF | `HeldValues.Functions` | `Given` | Supplied for the known callable |
| FV | `FunctionValueUses.CallFrame` | `Enter` | Activation for body slots |
| RS | `RefStructDefaults` | `takes` | Supplied for the candidate |
| IH | `IndexHandoffs` | – | SingleIndex |
| MW | `MemberWaits.Functions` | – | MemberRun.Inputs and Ordinal |
| LC | `BodyLowering.Calls` | – | MemberRun.Follow and the closed pack |
| LO | `BodyLowering.Operators` | – | MemberRun.Inputs for synthetic operands |

## Corrections

The [programs](../facts/ARGUMENTS.md#standard-pipeline-probes) ran with the
standard pipeline. Output numbers below are consecutive lines. Success has
empty stderr and a refusal has empty stdout.

| Decision | Program | Before | After |
|---|---|---|---|
| A8 | `ArgumentContextPack` | Exit 1, `MIST0132` at 17,21 | Exit 0, `1`, `0`, `2` |
| A8 | `ArgumentContextPackSuffix` | Exit 0, `0` | Exit 1, `MIST0132` at 12,18 |
| A9 | `ArgumentRefReturnPack` | Exit 1, `MIST0657` at 17,34 from the emitter fallback | Exit 1, byte-identical `MIST0657` from analysis |
| A10 | `ArgumentFrozenPackSuffix` | Exit 0, `5` | Exit 1, `MIST0138` at 17,23 |

* **A8** follows variadics 4.2 and 7.4. The last argument fills the writable
  suffix whether zero or several arguments fill the pack. Structured context
  7.1 and 7.5 protect the context local only when it is the writable destination.
* **A9** follows ref parameters 5.5 and 5.8. The suffix refers to the inner
  local. `EscapeAnalyzer.JudgeFrames` checks its lifetime through
  `RefLocalScopes.OutlivesSource`. The second walk in staged emission and its
  diagnostic are gone. The hand-built test now calls the analyzer and checks
  both nested and same-scope cases.
* **A10** follows purity 7.1–2. Lending an external mutable object to a frozen
  parameter is a read even when the method ignores it.

## Preserved decisions

The delivery rule gives the program comparison priority over migrating every
reader. At `57c22d0ec` the full sweep exposed two more changes. Neither program
is named by A8–A10 in the assigned inventory. Each prints `9` and exits 0 at
both endpoints, with empty stderr. The intermediate refusal was `MIST0272`
with empty stdout and exit 1 in both cases.

* **UW** retains `UnseenWrites.ByRef` for captured stores. In `PackRefTail`,
  `Change(1, 2, ref value)` writes a captured local. Following the suffix
  invalidated the zero proof at 26,18.
* **RT** retains the ordinal lookup in `ReturnedStorage.FieldArgument` for a
  returned field. In `ReturnedPackTail`, `Pick(0, new Cell(), this)` returns
  a reference into `this`. Substituting that receiver invalidated the zero
  proof at 19,18. A returned ref parameter still uses the A9 correction.

The single-element controls refuse the same proofs on both revisions. These
two retained paths still admit stale proofs. No sample required an exception.
The writable indexer probe succeeds on the starting revision, so A16 records
that result and preserves its handling descriptor.

## Tests

The counts use the effective xUnit tier and count each InlineData row.
Each cell is methods / cases. No methods or cases were added. The Tier 2
ref-rebind theory was retargeted in place, retaining its two cases.

| Changed test file | Tier | Before | After | Removed |
|---|---:|---:|---:|---:|
| ArgumentTargetsTests | 1 | 5 / 46 | 5 / 46 | 0 / 0 |
| CallArgumentsTests | 1 | 6 / 19 | 4 / 13 | 2 / 6 |
| LentEscapeDecisionTests | 1 | 2 / 8 | 1 / 4 | 1 / 4 |
| StrayRefTests | 1 | 3 / 8 | 2 / 7 | 1 / 1 |
| **Tier 1 total** | 1 | **16 / 81** | **12 / 70** | **4 / 11** |
| RefLocalScopesTests | 2 | 7 / 21 | 6 / 19 | 1 / 2 |
| StrayRefTests | 2 | 3 / 5 | 3 / 5 | 0 / 0 |
| **Tier 2 total** | 2 | **10 / 26** | **9 / 24** | **1 / 2** |

Tiers 3–6 and unclassified tests have zero methods and cases in these files.
The deleted cases exercised the retired positional helper, duplicate pairing
or the emitter fallback. `FlowContentTests.BothDirectionsKeepTheRefOrFrozenSuffix`
covers the common forward and reverse mapping. The target-type cases remain
with AT. Reader-specific diagnostics, ownership moves and loans retain their
own coverage. No test compiles a new program.

## State

The compiled metadata marks all six `ArgumentInput` backing fields and
`UsesTable.CallArgument.Ordinal` init-only. `ArgumentInput.At` constructs the
source row. The only added initializer outside a constructor is the assignment
of `Ordinal` by `UsesTable.Arguments` when creating the ownership row. There
are no new writes after construction, mutable collections or static fields.
A source scan of Mist found no thread-static, thread-local or async-local
compiler fields. The string `AsyncLocal` in `TreeBuilder.Contexts` describes
emitted program storage. The assembly scan found no writable user-declared
static fields under ProgramAnalysis, ProgramModel or Backends. The change
introduces no mutations of static objects.

## Verification

Builds, tests, format and program comparisons used .NET SDK 10.0.113 under
`taskpolicy -a` on macOS. The SDK pin was local to verification. The test
ledger and comparisons used `DOTNET_USE_POLLING_FILE_WATCHER=1`.

* `dotnet build Mist.slnx` succeeded with zero warnings and zero errors.
* `dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
* The full `dotnet test Mist.slnx` run via `tools/test-ledger/run.sh Mist.slnx`
  passed 29,342 tests in 102 seconds. The ledger at
  `TestResults/ledger/20261227-221533-1-sBE9NF` records 28,028 Mist, 333 CLI,
  935 Storm generator and 46 Storm consumer tests. Its failure list is empty.
  The result files confirm all 94 cases in the five changed files, all three
  shared suffix cases and `Testing_RunsUnderTheTestCommand` passed.

For both revisions the CLI used the standard pipeline and `--quiet` at the same
paths. The three libraries (`Testing`, `CSharpReferences/Lib` and
`EfCoreMigrations/App.Data`) used `build`. So did `GrowingUse`, whose unbounded
specialization is refused with `MIST0736`. The other 361 manifests used `run`.
The comparison checked exit status and both output streams byte for byte.

| Manifest root | Count | Identical | Exit 0 before | Exit 0 after |
|---|---:|---:|---:|---:|
| `samples` | 125 | 125 | 119 | 119 |
| `spikes/backend/staged/programs` | 201 | 201 | 188 | 188 |
| `spikes/backend/staged/facts/programs` | 39 | 36 | 20 | 19 |
| Total | 365 | 362 | 327 | 326 |

Only the two A8 probes and the A10 probe changed output. A9 changed the
diagnostic's producer. Both runs of `AllFeaturesV2` exited 0 with empty
stderr and matched all 112,314 bytes of the unchanged baseline. The Storm
submodule revision is unchanged.

The six nonzero sample results were identical in the sweep. `ClrRefReadonly`,
`Tuples`, `TypeAliases` and `TypeUnions` lack entry points (`MIST0108`).
The C# bridge builds of `CSharpReferences/App` and `EfCoreMigrations/App`
reported duplicate types with library outputs present (`MIST0074`).
In a second comparison, each app ran from a fresh copy of its tracked files
with `MistCommand` set to the compiler under test for the nested MSBuild call.
Both apps exited 0 on both revisions with empty stderr and identical stdout.
`CSharpReferences` printed `bridge:widget-1`, `list:True:2` and
`owner:True 3,99,2` on separate lines. `EfCoreMigrations` printed
`items=1, name=from Mist, quantity=7`.
