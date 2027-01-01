# Step 5 writes

MIST-4646 compares the standard pipeline at `2fa16a6b2` with `368579c88`.
[SourceWrite](../../../../Source/Mist/ProgramAnalysis/Content/SourceWrite.cs),
[SourceBinding](../../../../Source/Mist/ProgramAnalysis/Content/SourceBinding.cs)
and [SourceInitializer](../../../../Source/Mist/ProgramAnalysis/Content/SourceInitializer.cs)
describe writes before a graph or a generic closing is available.
[FlowWrites](../../../../Source/Mist/ProgramAnalysis/Flow/FlowWrites.cs) closes
those same descriptions into step content. The staged emitter keeps its
existing interface. [WriteEffects](../../../../Source/Mist/ProgramAnalysis/Content/WriteEffects.cs)
answers the different questions about possible mutation, definite filling,
capture, lending and escape.

## Measurements

| Measure | Before | After |
|---|---:|---:|
| Functions independently deriving a write outside Content and Flow | 106 | 0 |
| ProgramAnalysis C# files | 516 | 519 |
| ProgramAnalysis C# lines | 87,402 | 87,418 |
| All tracked lines under ProgramAnalysis including instructions | 87,480 | 87,496 |

Line counts include unterminated final lines. The function count is a source
audit. Count a method or constructor once when it maps an operation to a
destination, incoming or displaced value, old read, peer, access mode or
write effect. Local predicates and lambdas count with their enclosing method.
Parentheses distinguish overloads and files. This includes the old shared
producers outside Content and Flow. Reading a single bound property, using
an already identified result for provenance, traversing children, formatting
diagnostics or judging permissions does not derive a write.

## Readers

The [inventory](../facts/WRITES.md#answers-and-source-anchors) links each ID
to its current source. Of 71 IDs, 52 groups had functions in the count.
The other entries were already consumers, in Content or Flow, in lowering
or retired. W38 disappeared before the starting revision. W61–W71 extend
the original survey. Each row has zero independent derivations now.

| Reader | Functions before | Count | Reads now |
|---|---|---:|---|
| W01 · Deconstruction pairs and stores | `Pairs(public)`, `Pairs(recursive)`, `Stores`, `IsSplit` | 4 | Pairs recursively projects one converted RHS. Leaves preserves raw targets and Stores selects the pack underneath a spread. |
| W02 · Exchange stores and targets | `Stores`, `Written`, `TakeOf` | 3 | Exchanges supplies the ordered swap sides or single replacement. Taken sees through conversions and connects the receiving write to the take. |
| W03 · Compound expansion | `Expand` | 1 | LongForm caches one binary expansion per site using the open target and operand. The closed write retains the old read and result choice. |
| W04 · Fact transfer | `Step`, `Assign`, `Yielded`, `UsesLiftedUpdate` | 4 | Direct updates, deconstruction pairs, computed operands and crossed exchange pairs feed the saved-input and presence transfer. |
| W05 · Loop writes | `Writes` | 1 | Direct targets and MayOverwrite feed the back-edge reach and alias checks. Whole-self invalidation stays specific to updates. |
| W06 · Fact-flow writable arguments | `WrittenArguments` | 1 | MayOverwrite includes normalized slot borrows, writable arguments and storage loans, including collection Add. |
| W07 · Abstract view source history | `AbstractArgumentValues` | 1 | Direct writes contribute local sources. SourceBinding exposes initial and rebound referents. ArgumentInput.Exposed includes written ref markers. |
| W08 · Captured stores | `Of`, `Stores`, `ByRef` | 3 | Captured supplies leaf values, expanded compounds, crossed pairs and exposed referents. Writable follows the formal after a pack. |
| W09 · Unseen arguments | `AddByRef` | 1 | Writable supplies ref and out sources. Only unnamed referenced keys enter this set. |
| W10 · Object receiver mutation | `Written` | 1 | Direct targets supply receivers. FieldEffects adds calls that may mutate an object. |
| W11 · Object locality and lending | `Keeps`, `Lent` | 2 | Assignment identifies direct locals. Lent selects split targets, exchanged locals, exposures and possible argument writes. |
| W12 · Freshness candidates | `Created` | 1 | Direct values remove non-fresh holders including compounds. Exchanges, handed storage, unseen writes and ref binds also remove candidates. |
| W13 · Handed storage and shared aliases | `Places`, `Passed`, `Store`, `Reached`, `Aliases` | 5 | Passed and Referents follow bound inputs, ref calls and struct receivers. RefBind supplies the initial alias groups. |
| W14 · Returned storage stability | `Unassigned`, `Writes` | 2 | Redirected combines targets and handed places. MayWriteThrough uses the possible bindings at each store. ArgumentInput.For resolves the suffix. |
| W15 · Setter backing storage | `Written` | 1 | Direct targets identify writes to backing storage in a setter. |
| W16 · Definite assignment transfer | `Transfer`, `Judge` | 2 | Filled selects output writes on normal return. Direct targets, old reads, declaration and binding steps feed slot completion and recovery. |
| W17 · Graph evaluation/access | — | 0 | SourceWrite schedules acquisition, read, operand and store. SourceBinding supplies initializers. IsOutput acquires a place without a payload read. |
| W18 · Access direction | `Analyze`, `RecordAssignment`, `AssignmentDirection` | 3 | Record includes the spread operand. Access reads the old-value requirement. A returned reference still uses a getter. |
| W19 · Accessor context requirements | `Walk` | 1 | Leaves supplies the written and read-back maps. AppliedOperator identifies the operator. |
| W20 · Accessor closing discovery | `Of` | 1 | Leaf directions and returned-reference access select dispatch evidence. Exchanges retain both directions. |
| W21 · Origin collection | `Read` | 1 | Leaves supplies target and incoming value. SourceBinding identifies redirection. AppliedOperator supplies handed operands. |
| W22 · Readonly inference | `Writes(node)` | 1 | Leaf pairs and the compound destination feed outside-state and unowned-store checks. Assignment identifies reads of a target. |
| W23 · Readonly write diagnostics | `Judge` | 1 | Stores supplies normalized pairs. TakeOf and ExchangePairs join the receiving write and the taken source for diagnostics. |
| W24 · Readonly local and position checks | `WriteOf`, `Analyze` | 2 | Update supplies the written target for WriteThrough and permissions. Exchanged supplies both sides. SourceBinding identifies valid ref targets. |
| W25 · Purity and elsewhere-owned storage | `Run`, `MarkWritten(assignment)`, `JudgeNode` | 3 | Leaf storage and old reads supply access sets. Stores, compound results and ExchangePairs feed ownership and effect decisions. |
| W26 · Field effects | `Writes` | 1 | Update supplies the accessor, computed operation and target read. A direct field store alone implies no general field effect. |
| W27 · Implicit receiver writes | — | 0 | IndexCalls, IterationCalls and PatternCalls supply implicit receiver operations. These are potential effects without a direct store. |
| W28 · Ownership stores | `Assigning`, `Compounding`, `Swapping`, `Replacing` | 4 | Open writes supply the operand, computed value, repeated access and ordered exchange sides for moves, setter calls and old holdings. |
| W29 · Ownership binds and passing | `Declaring`, `Rebinding` | 2 | SourceBinding distinguishes aliasing from receiving. Bound argument rows and pattern steps identify other loans and introductions. |
| W30 · Retained array slots | `Resolve` | 1 | Exchange sides identify displaced loans. Retention uses the resulting slot change, literal index and current occupancy. |
| W31 · Handling stores | `StoresAt`, `References` | 2 | Stores supplies destination and payload, including setter inputs. Binding and return exposures are separate. |
| W32 · Handling flow transfer | `Apply`, `RelateContext`, `Relate` | 3 | Pairs, ExchangePairs, computed writes and SourceBinding update holdings. Record indexes the raw access without expanding a spread. |
| W33 · Handling round summaries | `WrittenAt` | 1 | Targets and binding exposures feed round summaries. Handed arguments carry the declared writable convention. |
| W34 · Value receiver writes | `ValueNames`, `Stores` | 2 | Leaves identifies old reads and destinations. Targets feeds receiver reach alongside call effects. |
| W35 · Value receiver binding flow | `Given`, `Filled` | 2 | SourceBinding, assignment and exchange pairs and Outputs feed alias and provenance transfer. |
| W36 · Reference/escape stores | `Stores`, `JudgeFrameStep`, `OutlivesSource`, `Settle` | 4 | Escaping supplies noncoalescing pairs and expanded compounds. SourceBinding supplies the ref cell and its new source. |
| W37 · Local lifetimes | — | 0 | Direct, Assignment, ExchangePairs and SourceInitializer supply held-value changes, displacements and installation sites. |
| W38 · Definite assignment of held locals | — | 0 | Retired before this task. There is no HeldAssignments class. Tracked slots use W16 and construction uses W51. |
| W39 · Task replacement | — | 0 | Assignment and Exchanged distinguish task replacement from observation of a held value. |
| W40 · Indexer handoffs | — | 0 | Assignment supplies setter index and value. An Update with an old read identifies repeated index access. |
| W41 · Function value storage | `Step`, `Exchange` | 2 | SourceBinding, assignment targets and ExchangePairs feed callable provenance. Both sides read the state before exchange. |
| W42 · Result error provenance | `Transfer`, `Exchanged` | 2 | A direct local update sets or clears the error tag. ExchangePairs transfers tags simultaneously and preserves the displaced result. |
| W43 · Assignment/contextual types | `Of`, `AssignedType`, `Assigned` | 3 | Update and replacement targets, incoming values and coalescing status select the type obligation. Rebinding requires identity. |
| W44 · Ref-struct receiver uses | `Uses`, `At`, `Confined` | 3 | Leaves distinguishes unread targets. Targets and Assignment identify written receivers including a whole self. |
| W45 · Staged writes and exchanges | — | 0 | Stores supplies ordered phases and peer places. Lowering acquires locations and saves reads. |
| W46 · Staged ref arguments | — | 0 | The call plan supplies closed inputs, passing modes and pack positions including output addresses. |
| W47 · Staged binding and construction | — | 0 | Step writes supply declaration, ref rebind and iteration slots. Tuple introductions and pattern bindings use their projections. |
| W48 · Staged release and acquisition stores | — | 0 | FilledSlot and lifetime duties supply storage and ownership changes. Flag stores belong to lowering. |
| W49 · Unknown view writes and exposure | `Written` | 1 | Update, Exchanged, Exposure and bound loans distinguish direct stores, setters, indirect mutation and lost writes. |
| W50 · Nested optional writes | — | 0 | Captured supplies possible writes. Reachability and lifted presence distinguish clearing from filling. |
| W51 · Per-location construction | — | 0 | Assignment supplies the target and value for construction state. Direct locals exclude coalescing writes. |
| W52 · Task value handoff | — | 0 | Assignment and replacement values supply stored task candidates alongside returns and initializer values. |
| W53 · Task local started or overwritten | — | 0 | Assignment identifies overwritten locals and task starts. Ignored arguments and earlier reads still depend on task state. |
| W54 · Private instance array writes | `ExchangesOwnElements`, `Visit`, `UseOf`, `StopsAt` | 4 | The two exchange targets, direct assignment, compound old read and operand identify array stores, growth and mutation. |
| W55 · Packed inherited storage | `Walk` | 1 | Update and Exposure supply destinations for packed receiver and ref restrictions. |
| W56 · Static refinement slot writes | `Node`, `Own` | 2 | Update supplies the written member and the stated operand to traverse for dependent slots. |
| W57 · Context write sites | `JudgeNode` | 1 | Direct targets identify context-bound names and diagnostic sites. ArgumentInput supplies the formal direction. |
| W58 · Refinement store sites | `NeedsFacts`, `Judge`, `CompoundValue` | 3 | Direct, Computed, ExchangePairs and SourceBinding supply operands, stored types, identity meetings and index proof sites. |
| W59 · Initializer storage uses | `Initializing` | 1 | SourceInitializer distinguishes a collection entry, setter and field. Failed entries have no executable flow write. |
| W60 · Bound argument effects | — | 0 | Bound inputs supply actual, formal, marker, direction and normalized slot location for each call convention. |
| W61 · Exchange permissions and types | `Operands`, `Analyze(exchange)`, `Analyze(assignability)` | 3 | Direct, Peer and Sides supply exchange diagnostics and assignment compatibility. |
| W62 · Ownership target uses | `Over`, `Indexing`, `Relocating`, `EscapingThrough` | 4 | Assignment and IsTarget identify tracked element stores, overwrites, relocation destinations and task escape roles. |
| W63 · Tuple and dependent meetings | `FindTupleMeetings`, `Site` | 2 | Assignment and replacement inputs supply tuple meetings and the position of a nested holding. |
| W64 · Reference receiver evaluation | `Lends`, `Evaluated` | 2 | Update identifies a direct receiver. Assignment supplies the target parts and RHS for the suspension check. |
| W65 · Task result home | `Of` | 1 | Assignment identifies the destination that keeps a task. A binding and a split have separate homes. |
| W66 · Yielded storage depth | `Value`, `ValueDepth` | 2 | Yielded supplies the incoming value or displaced slot for frame depth. The expanded compound has its own computed result. |
| W67 · Compound operand checks | `JudgeCompound` | 1 | The open target and operand supply the operator refusal. The operator rule retains its type and tie checks. |
| W68 · Closed writes and alias flow | — | 0 | The open descriptions close to FlowWrite. Binding reads RefBind and RefRebind from step content for the two alias lattices. |
| W69 · Replacement and release sites | — | 0 | Open assignment targets and FilledSlot supply construction, release, wait and exit queries. |
| W70 · Wait and lending inputs | — | 0 | Assignment, Operands and SourceBinding supply getter acquisition, lent operands and redirected owners. |
| W71 · Closure forwarding | — | 0 | Captured supplies the history for a closure that passes on a local. |

## Corrections

The [dispositions](../facts/WRITES.md#one-answer-is-wrong) link the rules
and controls. Entries give exit status and stdout on success, with empty
stderr. Refusals give exit status and diagnostic position on stderr, with
empty stdout. The before column uses this task's starting compiler.
[Places](step5-places.md#corrections) records the earlier failures.

| ID | Probe | Before | After | Decision |
|---|---|---|---|---|
| W-E1 | [OutInitializes](../facts/programs/OutInitializes/Program.mist) | 0 · `9` | 0 · `9` | W16 and W17 acquire the address and fill the slot on normal return. P-E1 removed MIST0220 at 11:39. OutOverwrite also prints `9`. |
| W-E2 | [PackRefTail](../facts/programs/PackRefTail/Program.mist) | 0 · `9` | 1 · MIST0272 at 26:18 | W08 follows the bound formal after the variable pack. The captured local can change even with two packed actuals. PackRefTailSingle has the same refusal. |
| W-E2 | [ReturnedPackTail](../facts/programs/ReturnedPackTail/Program.mist) | 1 · MIST0272 at 19:18 | 1 · MIST0272 at 19:18 | P-E6 fixed W14’s substitution of a packed argument for the suffix receiver. ReturnedPackTailSingle agrees. |
| W-E3 | [CompoundReceiverAlias](../facts/programs/CompoundReceiverAlias/Program.mist) | 1 · MIST0272 at 20:18 | 1 · MIST0272 at 20:18 | The operator can return the caller’s receiver. W12 drops freshness, as for PlainReceiverAlias (P-E5). |
| W-E4 | [ReturnedAfterRebind](../facts/programs/ReturnedAfterRebind/Program.mist) | 1 · MIST0272 at 22:18 | 1 · MIST0272 at 22:18 | W14 checks the binding at the later store. Redirecting the parameter changes the returned root as in ReturnedAfterAssignment (P-E4). |
| W-E5 | [AbstractAfterRebind](../facts/programs/AbstractAfterRebind/Program.mist) | 0 · `other closing` | 1 · MIST0649 at 41:35 | W07 exposes the new referent as in AbstractRefBind. A later alias store can replace the exact construction with a widened box. The earlier survey’s binder crash did not recur at this starting revision. |

* **W-E1** follows CLR ref interop §6.1–2 for the specific output convention over the general exclusion in §1. The written `ref` marker alone cannot require an old read.
* **W-E2** follows variadics §§4 and 7 and flow-sensitive inference §3. The bound suffix supplies the location for the capture summary. This retires UW from [arguments](step5-arguments.md#preserved-decisions).
* **W-E3** follows flow-sensitive inference §§3 and 8. An operator's computed result can replace the allocation.
* **W-E4** follows ref parameters §5.4–5. The binding changes first. The subsequent write acts on the location then named by the alias.
* **W-E5** applies the whole-body exposure rule for initial aliases to rebound referents as well, under ref parameters §5 and unknown type §8. A local history alone cannot prove an exact type once the location is exposed.

## Preserved decisions

No reader kept a separate derivation for a conflicting input. No sample
prevented a correction. The [twelve intentional differences](../facts/WRITES.md#the-readers-ask-different-questions-on-purpose)
remain. For example, a loop considers what a call may overwrite while
definite assignment credits only a guaranteed output on normal return.
A setter call and storing through a getter's returned reference preserve
their distinct access directions. Rebinding updates the cell, exposing
its source without writing the payload. The rules still decide reach,
lifetime, permissions, and which facts survive a join.

The controls are byte-identical across both runs. `OutOverwrite` prints
`9`, and `RefRebind` prints `1 9`. `PackRefTailSingle`,
`ReturnedPackTailSingle`, `PlainReceiverAlias` and `ReturnedAfterAssignment`
report MIST0272 at 26:18, 19:18, 20:18 and 22:18 respectively.
`AbstractRefBind` reports MIST0649 at 41:35. `TupleTarget` reports MIST0210
at 9:9. The [three unreachable differences](../facts/WRITES.md#no-admitted-program-reaches-the-difference)
remain gated by assignability, operator declarations and ref-local binding.

## Tests

Entries count methods / cases using the class tier, each Fact and each
InlineData row. The final TRX counts agree with these five classes.

| Class | Tier | Before | After | Removed | Added |
|---|---:|---:|---:|---:|---:|
| DeconstructionsPairsDecisionTests | 1 | 12 / 12 | 12 / 12 | 0 / 0 | 0 / 0 |
| UnseenWriteDecisionTests | 1 | 2 / 19 | 2 / 19 | 0 / 0 | 0 / 0 |
| ReadonlyLocalReceiverTests | 1 | 21 / 93 | 20 / 85 | 1 / 8 | 0 / 0 |
| Tier 1 total | 1 | 35 / 124 | 34 / 116 | 1 / 8 | 0 / 0 |
| AbstractArgumentValueTests | 2 | 2 / 17 | 2 / 18 | 0 / 0 | 0 / 1 |
| FlowWriteContentTests | 2 | 14 / 16 | 14 / 16 | 0 / 0 | 0 / 0 |
| Tier 2 total | 2 | 16 / 33 | 16 / 34 | 0 / 0 | 0 / 1 |
| All changed files | | 51 / 157 | 50 / 150 | 1 / 8 | 0 / 1 |

`HandBuiltModel` and `TestRequests` are helpers. No other tiers or
unclassified cases occur in these files. Removing `WriteOf` removed one
bare-read test and seven duplicate update forms. Readonly tests still
check `WriteThrough` directly. The producer tests cover compound and
exchange behavior. The existing suffix case checks both the content
destination and capture summary. One new Tier 2 row tests exactness after
a ref rebind and alias store. All inputs are built by hand. No new test
compiles a program.

## State

All twelve new backing fields are init-only. `SourceWrite` has `Site`,
`Kind`, `Target`, `Value`, `OldRead`, `Peer` and `Result`. `SourceBinding`
has `Local`, `Source`, `Kind` and `Peer`. `SourceInitializer` has `Entry`.
The only extra assignments outside the constructors are the `with`
initializer for `Target`, `Value` and `OldRead` in `SourceWrite.Leaves`,
the sole writer of those copies. No added field changes after initialization.
The compound expansion cache stays on its owning instance.

A source search under Source/Mist found no thread-static, thread-local
or async-local field. TreeBuilder constructs an AsyncLocal type reference
for emitted code. Reflection over declared static fields of non-generated
types in ProgramAnalysis, ProgramModel and Backends found 791 constants
and 183 init-only fields, zero writable. Readonly references alone cannot
establish deep immutability. Source review found no new shared mutation.

## Verification

The SDK was 10.0.113 on macOS arm64. Builds, tests and project runs used
`taskpolicy -a`. No Storm, emitter or baseline file changed.

* `dotnet build Mist.slnx` succeeded with zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
* `tools/test-ledger/run.sh Mist.slnx` ran the full solution tests in 126 seconds.
  All 29,344 passed, with 28,030 Mist, 333 CLI, 935 Storm and 46 Storm consumer
  cases, zero skipped. The ledger is `TestResults/ledger/20261227-233555-2-o35WKG`.
  The earlier ProgramAnalysis run passed 17,120 cases in
  `TestResults/ledger/20261227-232953-1-6PetO2`.
* At each revision the built CLI ran every tracked project under the three
  roots with `run <project> --quiet`, using `build` for Testing,
  CSharpReferences/Lib, EfCoreMigrations/App.Data and GrowingUse. The latter
  reports MIST0736. The suite also ran `Testing_RunsUnderTheTestCommand`.
  Both bridge apps ran first with the matching CLI. The CLR fixture follows
  the [call probe instructions](../facts/CALLS.md#standard-pipeline-probes).
  The comparison checks exit status and both byte streams separately.

| Projects | Count | Exit 0 before | Exit 0 after | All three identical |
|---|---:|---:|---:|---:|
| samples | 125 | 121 | 121 | 125 |
| spikes/backend/staged/programs | 201 | 188 | 188 | 201 |
| spikes/backend/staged/facts/programs | 39 | 16 | 14 | 37 |
| Total | 365 | 325 | 323 | 363 |

Both AllFeaturesV2 runs exited 0 with empty stderr and matched all 112,314
bytes of the unchanged baseline. ClrRefReadonly, Tuples, TypeAliases and
TypeUnions still report MIST0108 for a missing entry point. Only PackRefTail
and AbstractAfterRebind changed. These comparisons and tests establish the
observed decisions for the exercised inputs. They cannot prove equivalence
for every possible program.

## Closing Step 5

The four reports count functions by question. One method can contribute to
more than one question. Reader groups include producers and consumers.

| Task | Inventory IDs | Groups with derivations | Functions before | Left at that task | Left now | C# lines after | Suite cases after |
|---|---:|---:|---:|---:|---:|---:|---:|
| [Arguments](step5-arguments.md) | 47 | 38 | 49 | 2 | 0 | 87,291 | 29,342 |
| [Calls](step5-calls.md) | 41 | 32 | 110 | 0 | 0 | 87,377 | 29,341 |
| [Places](step5-places.md) | 53 | 41 | 148 | 0 | 0 | 87,402 | 29,351 |
| Writes | 71 | 52 | 106 | 0 | 0 | 87,418 | 29,344 |
| Total | 212 | 163 | 413 | 2 | 0 | | |

All 163 groups with independent derivations now share the answers.
Of 413 derivations, 411 moved in their own task. The arguments comparison
protected two programs until P-E6 resolved RT and W-E2 resolved UW. None
remain. The other 49 IDs cover existing consumers or producers outside
the count and retired W38.

All 18 error labels now meet their rules, with overlaps across tasks.

* A8 binds context suffixes, A9 moves the existing ref escape refusal to analysis and A10 checks frozen suffixes.
* C10 and C11 omit discarded property and index reads. C12 already observed the first demanded read in order. C13 covers indirect waits in patterns, extensions and construction.
* P-E1 fills outputs, P-E2 and P-E3 reject self-takes through folded offsets or aliases, P-E4 tracks redirected parameters, P-E5 invalidates compound freshness and P-E6 locates returned suffixes.
* W-E1 shares P-E1. W-E2 covers captured suffixes and P-E6. W-E3 and W-E4 share P-E5 and P-E4. W-E5 invalidates exactness after rebind.

From `7a04dffd` to `368579c88`, analysis grew from 87,236 to 87,418 C#
lines and 87,314 to 87,496 total lines. Changed test files across the four
reports went from 170 methods / 533 cases to 168 / 522. They removed
10 / 29 and added 8 / 18. The solution went from 29,355 cases (inferred
from the arguments run and its 13 removals) to 29,344, down 11.
