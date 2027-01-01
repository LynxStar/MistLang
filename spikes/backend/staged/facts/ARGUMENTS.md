# Which parameter gets each argument

MIST-4643 updates the MIST-4595 inventory against `7a04dffd` and the implementation
at `aaf229e91`. The [step 5 report](../notes/step5-arguments.md) gives the measured
changes and the two decisions held fixed by the program comparison.

## The answer

[ArgumentInput](../../../../Source/Mist/ProgramAnalysis/Content/ArgumentInput.cs)
is the source occurrence of an input in [step content](CONTENT.md).
`Of` reads calls, creations and constructor clauses. `Bind` enumerates the supplied
arguments of a signature. Both use `At`, the same operation that
[FlowContent.Bind](../../../../Source/Mist/ProgramAnalysis/Flow/FlowInputs.cs)
uses before expanding a spread. These queries work on hand-built nodes and on
roots without a body graph. They need no ambient body, cache or mutable state.

* `Index` identifies the supplied occurrence, even when two occurrences have the same expression.
  `WrittenRef` is nullable because a supplied argument may have no source marker.
* `Ordinal` and `Formal` identify the declared slot. `Slot` delegates the inward
  prefix and suffix rule to [ValuePack.SlotOf](../../../../Source/Mist/ProgramModel/Construction/Binding/ValuePack.cs).
  `In` reads the corresponding entry of a parallel declaration or bound type list.
  `For` finds the actual for a single formal. `MemberRun.For` enumerates all closed
  rows, including the source declaration of a specialized extension.
* [ArgumentTargets](../../../../Source/Mist/ProgramAnalysis/Content/ArgumentTargets.cs)
  projects the closed destination of each occurrence. A pack can collect no arguments,
  one whole collection or multiple elements. An unresolved region can require one
  tuple proof. The binder still owns overload selection and substitution.
* `FlowContent.Project` finishes the [BoundInput](../../../../Source/Mist/ProgramAnalysis/Content/BoundInput.cs)
  with its target, pack index, projection and transport. The body view adds location
  and order. An empty spread evaluates without supplying a formal, and an omitted
  native default supplies a formal without a source evaluation. Neither enters the
  source-argument enumeration.

## Inventory

Paths are relative to [ProgramAnalysis](../../../../Source/Mist/ProgramAnalysis/)
except for the final two rows in [Staged](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/).
Queries without an owner belong to `ArgumentInput`. Rows split distinct readers
even when several are in one file.

| ID | Reader | Current input and decision |
|---|---|---|
| FF | [`Rules/FactFlow`](../../../../Source/Mist/ProgramAnalysis/Rules/FactFlow.cs) | Uses `MayWrite` and the original location for a slot borrow, including loop changes and initializer Add. |
| BH | [`Refinements/BodyHolders`](../../../../Source/Mist/ProgramAnalysis/Refinements/BodyHolders.cs) | Uses `SuppliesPlace` for provenance and `Writable` for handoffs. Returned places and the receiver still contribute. |
| UW | [`Refinements/UnseenWrites`](../../../../Source/Mist/ProgramAnalysis/Refinements/UnseenWrites.cs) | Uses `Writable` in `AddByRef`. Captured stores in `ByRef` retain the positional filter for `PackRefTail`. |
| AV | [`Rules/AbstractArgumentValues`](../../../../Source/Mist/ProgramAnalysis/Rules/AbstractArgumentValues.cs) | Uses `Exposed` for a written marker or a declaration passing a location. |
| EF | [`Rules/EscapeAnalyzer.Frames`](../../../../Source/Mist/ProgramAnalysis/Rules/EscapeAnalyzer.Frames.cs) | Uses `WritableReference` for destinations and checks frame-bound sources separately. |
| CA | [`Rules/ContextAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/ContextAnalyzer.cs) | Reads `Of` and passes the modifier to `PositionDecision.WritableArgument` for the diagnostic wording. |
| UT | [`Ownership/UsesTable.Calling`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.Calling.cs) | Uses `Bind`, `In`, `WrittenRef` and `PackSize` for the ownership row and its report type. The same path handles chain arguments. |
| UI | [`Ownership/UsesTable.Calls`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.Calls.cs) | Uses `IndexParameter` and the ordinary UT projection for Add. A setter value remains a synthetic operand. |
| US | [`Ownership/UsesTable.Stores`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.Stores.cs) | Uses the shared `IndexArguments` from UI before the setter value. |
| UL | [`Ownership/UsesTable.Calling`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.Calling.cs) | Compares the row's `Ordinal` with the declared returned-loan parameter. |
| UE | [`Ownership/UsesTable.RetainedElements`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.RetainedElements.cs) | Uses `For(call, ordinal)` to obtain a storage precondition's index key. |
| CT | [`CallArguments`](../../../../Source/Mist/ProgramAnalysis/CallArguments.cs) | Uses `Bind` in `Paired` for transfer descriptors. Only tests consume `Of` since clone demand left the pipeline. Production uses `Callee`. |
| HC | [`Handling/CalledMember`](../../../../Source/Mist/ProgramAnalysis/Handling/CalledMember.cs) | Uses `DeclaredBy`, `CanWrite` and `IndexParameter` for descriptors. Setter values use their accessor's value parameter. |
| AT | [`Content/ArgumentTargets`](../../../../Source/Mist/ProgramAnalysis/Content/ArgumentTargets.cs) | Projects closed targets with `Slot` and `Collected`. Handles native defaults, whole collections and unpaired tuple regions. |
| VT | [`ValueTargets`](../../../../Source/Mist/ProgramAnalysis/ValueTargets.cs) | Combines AT with `Formal` and `In` for storage identity and the abstract slot. |
| AC | [`Rules/ArgumentClosings`](../../../../Source/Mist/ProgramAnalysis/Rules/ArgumentClosings.cs) | Uses AT and `Bind` for the occurrence target, formal, output mode and slot meeting. |
| AS | [`Rules/RefinementAnalyzer.Facts`](../../../../Source/Mist/ProgramAnalysis/Rules/RefinementAnalyzer.Facts.cs) | Uses `Sibling` for both proof paths. Flattened calls still decline sibling substitution. |
| AI | [`Rules/RefinementAnalyzer.Sites`](../../../../Source/Mist/ProgramAnalysis/Rules/RefinementAnalyzer.Sites.cs) | Uses `SingleIndex` with the index's bound type. |
| AG | [`Rules/RefinementAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/RefinementAnalyzer.cs) | Uses `SliceParameters` and `IndexParameter` for generated extent and offset proofs. |
| SR | [`Rules/StrayRefAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/StrayRefAnalyzer.cs) | Checks `WrittenRef` against the formal, preserving failed declarations and constructor constraints. |
| UR | [`RefArguments`](../../../../Source/Mist/ProgramAnalysis/RefArguments.cs) | Uses `Of` for marked positions, including chains. Missing marker data incurs no syntax obligation. |
| SB | [`SlotBorrowArguments`](../../../../Source/Mist/ProgramAnalysis/SlotBorrowArguments.cs) | Uses `Of` and `In(parameterTypes)` for typed slot identity and the actual marker. |
| PA | [`Rules/PositionAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/PositionAnalyzer.cs) | Uses `Writable`, `LendsOriginal` and `Ordinal` for addressability and write-through checks. |
| PI | [`Packed/PackedInheritedBodies`](../../../../Source/Mist/ProgramAnalysis/Packed/PackedInheritedBodies.cs) | Uses `Bind` with the packed-body reference check and readonly temporary exemption. |
| U | [`UnknownViewPlaces`](../../../../Source/Mist/ProgramAnalysis/UnknownViewPlaces.cs) | Uses `PassesLocation` to find exposed paths. `UnknownViewReferences` asks about declarations alone. |
| LV | [`Flow/LentValues`](../../../../Source/Mist/ProgramAnalysis/Flow/LentValues.cs) | Uses `LendsStorage` and the formal for temporary loans, then selects the fresh leaves. |
| VN | [`ValueNames`](../../../../Source/Mist/ProgramAnalysis/ValueNames.cs) | Uses `Ordinal` for the callee body, the ref flags for storage and `IsOutput` for alias updates. |
| PT | [`Flow/PassedTasks`](../../../../Source/Mist/ProgramAnalysis/Flow/PassedTasks.cs) | Uses `At` against the source declaration for task destinations. Task elements and handovers reuse this answer. |
| TH | [`Flow/TaskHolders`](../../../../Source/Mist/ProgramAnalysis/Flow/TaskHolders.cs) | Filters `Of` by ref direction and named holder. |
| RH | [`Flow/RelevantHandoffs`](../../../../Source/Mist/ProgramAnalysis/Flow/RelevantHandoffs.cs) | Uses `Of` for ref exclusion and the occurrence index for PT. |
| FS | [`FrameScopes`](../../../../Source/Mist/ProgramAnalysis/FrameScopes.cs) | Uses the bound modifier to distinguish the referent from the held value. |
| RD | [`RefLocalScopes`](../../../../Source/Mist/ProgramAnalysis/RefLocalScopes.cs) | Uses `Bind` and `SingleIndex` for the depth of lent storage and getter reads. |
| RT | [`Refinements/ReturnedStorage`](../../../../Source/Mist/ProgramAnalysis/Refinements/ReturnedStorage.cs) | Uses `For` by formal identity for returned references. `FieldArgument` retains the positional field-root projection for `ReturnedPackTail`. |
| OR | [`Origins.Referents`](../../../../Source/Mist/ProgramAnalysis/Origins.Referents.cs) | Uses the ref modifier in addition to the source's changeability. |
| OS | [`OriginSurvey`](../../../../Source/Mist/ProgramAnalysis/OriginSurvey.cs) | Uses the ref flag and `RetainsOrLeases` for alias and escape marks. |
| PL | [`PurityJudge.Calls`](../../../../Source/Mist/ProgramAnalysis/PurityJudge.Calls.cs) | Reads frozen ownership and `ReadsWholeCollection` on the supplied input. |
| PE | [`PurityJudge.Exits`](../../../../Source/Mist/ProgramAnalysis/PurityJudge.Exits.cs) | Uses the ref flag and PT's retained task test before treating a value as moved. |
| LL | [`Flow/LocalLifetimes.Changes`](../../../../Source/Mist/ProgramAnalysis/Flow/LocalLifetimes.Changes.cs) | Uses `At`, `Lends` and ownership for scoped handoffs, including chain and held operands. |
| FE | [`Refinements/FieldEffects`](../../../../Source/Mist/ProgramAnalysis/Refinements/FieldEffects.cs) | Uses `At` for Add and `Bind` for calls. Handed locations and effectful function arguments can invalidate fields. |
| IA | [`InstanceArrays`](../../../../Source/Mist/ProgramAnalysis/InstanceArrays.cs) | Uses `Formal` and `PassesLocation` while retaining the arity and body gates on forwarding. |
| HF | [`Handling/HeldValues.Functions`](../../../../Source/Mist/ProgramAnalysis/Handling/HeldValues.Functions.cs) | Uses `Supplied` for a known lambda or method reference, including hypothetical runs. |
| FV | [`FunctionValueUses.CallFrame`](../../../../Source/Mist/ProgramAnalysis/FunctionValueUses.CallFrame.cs) | Uses `Activation` to initialize body locals, preserving missing arguments and getter inputs. |
| RS | [`RefStructDefaults`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs) | Uses `Supplied` against the candidate signature in the dispatch test. |
| IH | [`Flow/IndexHandoffs`](../../../../Source/Mist/ProgramAnalysis/Flow/IndexHandoffs.cs) | Uses `SingleIndex` on the plain index path before judging payload ownership. |
| MW | [`Flow/MemberWaits.Functions`](../../../../Source/Mist/ProgramAnalysis/Flow/MemberWaits.Functions.cs) | Already reads `MemberRun.Inputs` and each `Ordinal` in the selected implementation. |
| LC | [`Steps/BodyLowering.Calls`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Calls.cs) | Uses `MemberRun.Follow`, `Inputs` and the pack projection in `BodyLowering.Packs` for calls, constructions and transfers. |
| LO | [`Steps/BodyLowering.Operators`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Operators.cs) | Reads `Inputs` for operators and conversions. Deferred forwarding and accessors use the run's forwarded and synthetic inputs. |

## Coverage by model kind

The shared input sequence belongs to a member run. The [flow dispatcher](../../../../Source/Mist/ProgramAnalysis/Flow/FlowContent.cs)
and [member actions](../../../../Source/Mist/ProgramAnalysis/Flow/FlowMembers.cs)
determine which runs a step contains. Child evaluations keep their own inputs.

| Site | Local input sequence |
|---|---|
| Invocation | Named or indirect arguments, projected Invoke metadata if present, and empty spreads. A catch adapter takes its operation as callable and passes the rest. A dropped task runs a wait. |
| Construction and constructor delegation | Selected constructor slots, with fresh or self receiver. Initializer entries have their own runs. A default block has no written arguments. |
| Function reference | Forwarded signature slots, expanded against the delegate shape when a pack closes. Lambda creation has no invocation inputs. |
| Unary, binary, compound, explicit and implicit conversion | Selected operator operands. Primitive operations have no method formals. The compound read can precede the operator and store. |
| Index, member, assignment, swap, replace, initializer | Explicit index or generated offset and extent. An accessor write can add a setter value. A returned address uses a getter. An initializer Add has one supplied value. |
| Iteration, tuple deconstruction and element conversions | Enumerator and element receivers or the selected conversion input. |
| Property and list patterns | Projected receiver, count, generated index and slice inputs at their own steps. |
| Formatting, structural comparison, clone and drop | Selected callback or projected receiver and any generated inputs. |
| Other expressions, statements and patterns | No additional local argument pairing. Context bindings, receivers, captures and dependent reads have their own roles. |

## Decisions on differences

### Different questions on purpose

| ID | Difference and reason |
|---|---|
| A1 | **Can write versus can alias.** CA asks whether a context binding can be reassigned, so ref/out is the relevant distinction. AV, U and BH's all-place query can appropriately include readonly aliases or slot borrows because they are tracking exposure or provenance. EF selects a writable ref-struct destination. The CLR spelling separates `in`, `ref` and `out`. An `out` location gets written but contributes no input value to sibling proof. See [CLR ref interop](../../../../specs/clr-ref-interop/requirements.md) and [ref parameters](../../../../specs/ref-parameters/requirements.md). |
| A2 | **Mutable reachable state versus writable variable.** FF invalidates facts for storage lending even without an explicit byref modifier. A borrowed mutable owned struct can denote original storage. U and IA can use a broad location predicate for their respective exposure checks. LV additionally needs whether the actual argument is a temporary and whether it belongs to a loan scope. A borrowed reference object can have mutable state through a by-value object reference, while a readonly ref may alias a variable without letting the callee assign it. See [ownership-v3](../../../../specs/ownership-v3/requirements.md) and [readonly contexts](../../../../specs/readonly-contexts/requirements.md). |
| A3 | **Original location versus readonly copy.** AV's `PassesLocation` is declaration-facing, while FF and LV use `LendsStorage` for the input type and PA distinguishes original and private copy. LC can represent a location-backed borrow by an address in a closed value representation and narrowly refuses some optional/union forms. These differences belong to separate pass-mode fields, followed by a check for aliasing original storage. See [LendingConvention](../../../../Source/Mist/ProgramModel/Construction/Binding/LendingConvention.cs#L24). |
| A4 | **Parameter identity versus target type.** FF, UR and CA need the declaration slot and modifier. AT and SB need the closed type of the actual occurrence. AS's sibling-value proof declines substitution across flattened signatures while its ordinary argument proof uses pack-aware targets. This is an explicit conservative proof boundary. Fixed pack elements, a whole native params collection, and a symbolic spread region have different closed targets. See [variadics Requirements 7–8 and 13](../../../../specs/variadics/requirements.md#L149). |
| A5 | **Binding versus downstream ownership.** UT, CT, LL, PT, RH, PL and HC overlay different policies. A declared value slot can move an owned value, lend it, copy it for a foreign call, or let a task escape. The pass mode identifies what storage/reference went in. Lifetime, retention, consumption and inferred purity depend on recipient and rule. Keep receiver grants distinct from positional arguments. See [ownership-v3](../../../../specs/ownership-v3/requirements.md) and [drop semantics](../../../../specs/drop-semantics/requirements.md). |
| A6 | **Written ref versus binding and materialization.** SR detects a marker with no compatible position, UR finds a missing marker, SB checks identity against specialized storage, and PA judges addressability and mutability. An empty spread has evaluation with no formal slot, while a native default has a formal slot with no written evaluation. Named calls, function values and synthesized handler/setter operands also differ in whether they have a reachable declared formal object. See [EmptySpread](../../../../Source/Mist/ProgramModel/Model/Expressions/EmptySpread.cs#L7) and [variadics Requirement 8](../../../../specs/variadics/requirements.md#L165). |
| A7 | **Activation versus binding.** HF and FV enter an already chosen callable. RS tests a particular dispatch candidate. `Activation` pairs the target's local slots with source occurrences in order, including missing values for FV. `Supplied` keeps only supplied values. LC reads the closed run and follows its schedule. |
| A11 | **Synthetic inputs.** An index key and setter value have separate roles. A generated slice takes start and extent. Handling uses the accessor's own value parameter. See A16 for the limit on the handling descriptor. |
| A16 | **Writable indexers are reachable.** `ArgumentIndexerRef` writes through the key without a surface ref marker. The previous observation of `MIST0626` no longer holds. HC's index descriptor keeps its existing false writable flag. Changing that handling decision is outside A8–A10. |

### Wrong answers corrected

| ID | Decision |
|---|---|
| A8 | **Fixed suffix after a pack.** A zero-width middle cannot take the suffix. Additional middle arguments cannot take its modifier. Apply [variadics 4.2 and 7.4](../../../../specs/variadics/requirements.md#requirement-7-value-side-of-a-pack) to the supplied count. A context-bound value can be read, but a writable destination would reassign it under [structured context 7](../../../../specs/structured-context/requirements.md#requirement-7-context-binding-semantics). |
| A9 | **Returned storage.** The actual lent to a suffix ref contributes its depth to the result. The reverse lookup follows formal identity. [Ref parameters 4–5](../../../../specs/ref-parameters/requirements.md#requirement-5-ref-local-syntax-and-semantics) require the source to outlive the ref local. `EscapeAnalyzer.JudgeFrames` reports `MIST0657` through `RefLocalScopes.OutlivesSource`. The emitter performs no second check. |
| A10 | **Frozen input.** `JudgeLends` checks the actual bound to a frozen suffix even when the pack is empty and the formal is unused. Lending mutable external storage as frozen counts as a read under [purity 7](../../../../specs/purity/requirements.md#requirement-7-deterministic). |

### Preserved decisions

The two independently named probes in [WRITES W-E2](WRITES.md) and
[PLACES P-E6](PLACES.md) are outside the allowed output changes. The captured
store filter in UW and returned **field** substitution in RT therefore remain
positional. Both probes print `9`. Migrating those paths made each refuse an
unproved zero with `MIST0272`. RT's returned **ref parameter** uses the shared
answer. No diagnostic or filename is special-cased.

### Unreachable as a valid argument binding

| ID | Difference and reason |
|---|---|
| A13 | **Ref operator parameter.** Bare ref on a Mist operator/cast operand is parsed to issue the declaration diagnostic. No valid source overload admitted by that rule can have its operator parameter reassigned through a written ref input. Keep invalid declarations available for diagnostics. See [ref parameters Requirement 1, criterion 2 and Requirement 14, criterion 12](../../../../specs/ref-parameters/requirements.md#L37). |
| A14 | **Flat pack with too few inputs to fill fixed slots.** The normal binder refuses before the call can run. `SlotOf` assigns positions only after `AcceptsCount` validates arity. Omitted defaults use their own path. See [variadics Requirements 4.6 and 7.6](../../../../specs/variadics/requirements.md#L110). |
| A15 | **Positional parameter for an empty spread or plain receiver.** The spread can execute and the receiver can be writable storage. Neither fills a positional argument slot as a consequence of that operation. Any CLR adapter argument used for a receiver follows the selected receiver convention and carries its own role. |
| A12 | **A closed ordinal clamped to the wrong source formal.** The clamp in `DeclaredBy` would be wrong on an expanded list with displaced slots, but the only production assignment to `Method.SourceDeclaration` is receiver specialization of an extension. That specialization uses a one-for-one `ConvertAll` and preserves `IsFlattened` on the selected method. Overload resolution can expand a separate working list without creating the mismatched source-pointer case. Keep both identities in the shared fact to preserve that distinction. See [ExtensionSpecialization](../../../../Source/Mist/ProgramModel/Construction/Binding/ExtensionSpecialization.cs#L27) and [OverloadResolution](../../../../Source/Mist/ProgramModel/Construction/Binding/OverloadResolution.cs#L752). |

## Standard-pipeline probes

SDK 10.0.113, `mist run <directory> --quiet`. Numbers separated by commas
denote consecutive stdout lines. A diagnostic denotes exit 1, empty stdout
and the indicated stderr code and source position. Printed values denote exit
0 with empty stderr.

| Project | At `7a04dffd` | After |
|---|---|---|
| [ArgumentPackControl](programs/ArgumentPackControl/Program.mist) | `0, 1, 2` | `0, 1, 2` |
| [ArgumentContextPack](programs/ArgumentContextPack/Program.mist) | `MIST0132 (17,21)` | `1, 0, 2` |
| [ArgumentContextPackSuffix](programs/ArgumentContextPackSuffix/Program.mist) | `0` | `MIST0132 (12,18)` |
| [ArgumentRefReturnControl](programs/ArgumentRefReturnControl/Program.mist) | `MIST0657 (17,34)` | `MIST0657 (17,34)` |
| [ArgumentRefReturnPack](programs/ArgumentRefReturnPack/Program.mist) | `MIST0657 (17,34) via emitter` | `MIST0657 (17,34) via analysis` |
| [ArgumentFrozenPackSuffix](programs/ArgumentFrozenPackSuffix/Program.mist) | `5` | `MIST0138 (17,23)` |
| [ArgumentFrozenPackControl](programs/ArgumentFrozenPackControl/Program.mist) | `MIST0138 (17,26)` | `MIST0138 (17,26)` |
| [ArgumentIndexerRef](programs/ArgumentIndexerRef/Program.mist) | `2, 2` | `2, 2` |
| [PackRefTail](programs/PackRefTail/Program.mist) | `9` | `9` |
| [ReturnedPackTail](programs/ReturnedPackTail/Program.mist) | `9` | `9` |
