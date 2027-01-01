# Waits and places

Measurements start at `3000cae49` on `spike/staged-waits`. The two newly running samples are `ResultFoundation` and `SubstructuralFieldDiscipline`. Of the 153 members marked by stage 4, **64 were marked solely because unrelated function values shared a signature**.

## Four outcomes

| Form | Result | Evidence and owner |
| --- | --- | --- |
| Constructor wait | Brought over | `MemberWaits` already follows construction, delegation and cleanup. `Representation.CompletesSynchronously` uses the existing blocking convention for a constructor, just as for a getter. `WaitSafety` and the tree use that signature. Construction completes before returning the instance. `CallWaitingConstructor` prints `7`. `SubstructuralFieldDiscipline` matches all 36 lines, including the task and value-task holders. |
| Field of a moving receiver | Brought over | The bound field path already identifies storage. `BodyLowering.Places` accepts it even when taking the receiver. Explicit Result factories use the same `FlowContent.ValueOf` wrap action as implicit formation, with the selected case preserved even for coincident payload types. `BodyLoans` keeps a lent temporary alive through the binding of its payload. `ResultFoundation` matches all 143 lines. |
| Constructed unknown view | Brought over | `AbstractAfterRebind` prints `other closing`. The standard run exits 134 at dynamic dispatch. `CloseDeclarations` reaches implementation bodies and field initializers when construction reaches a view. `TypeLayout` and `Representation` provide separate names for its interface and instance. `TreeBuilder` constructs the latter. Both it and widened concrete instances implement the same read contract. |
| Reference returned after an empty pack | Brought over as a language refusal | `ArgumentRefReturnPack` gets `MIST0657` at line 17, column 34, as does the fixed-arity control. Standard reaches a generated C# ref-assignment failure reported as `MIST0003`. `RefLocalScopes.EscapingRebind` compares the source and bound inputs with the destination scope. `ProgramFacts` exposes that result for staged diagnostic reporting before emission. Existing rule decisions stay unchanged. |

### What settles the two exceptions

* [Unknown type](../../../../specs/unknown-type/requirements.md) 7.4 and 8.1 allow the local and the widening. Requirement 5.7 excludes a source expression spelling `new Box<unknown>`. The body here constructs `new Box<T>` in an open generic method. [Unknown readonly semantics](../../../../specs/unknown-readonly-semantics/requirements.md) 7 and 8 govern the resulting view and the open body. [Ref parameters](../../../../specs/ref-parameters/requirements.md) 5.4–5.5 make the rebind select the first slot and the assignment through it store the second object. The abstract reader must see that object's tag.
* [Variadics](../../../../specs/variadics/requirements.md) 4.2–4.3 and 7.4 bind the suffix from the right even with no pack elements. The returned reference names `inner`. Ref parameters 5.5, 5.8 and 6.1 prohibit rebinding an outer alias to that shorter-lived location. A surviving suffix in `WaitsPack` prints `13` after a write through the original variable.

### Minimum additional reach

After the field path opened, `ResultFoundation` also reached a Mist-defined arithmetic body on a primitive, whose storage has no emitted declaration. `CloseDeclarations.OperatorCarriers` supplies a static host for unambiguous reached operator bodies on such owners. Signatures keep the original method keys and use the host for C# calls. Overloaded families remain outside this change. `ProofArithmetic` retains its exact `MIST0736` for a missing `Int32.op_Multiply` signature. No conversion routes or .NET-supplied implementations were added.

## Which members wait

I compared closed member keys, declared async flags, suspension operations and waiting function types in temporary census traces. A control removed just the indirect and caught signature edges. That cut 153 marks to 89, but would miss real waiting callbacks. With source flow enabled the same 89 remained. A second control omitted the seed for an explicit async declaration, leaving 80. The final census uses that body effect. A possible wait means a reachable operation or cleanup can demand completion. It need not block on a particular run.

| Original marks | Explanation | Count |
| --- | --- | ---: |
| Can wait | 51 implicit and 29 declared async bodies, including obligations at scope exit | 80 |
| Signature alone | 34 members with ordinary invocations, nine with caught calls and 21 further callers | 64 |
| Declaration alone | The four async helpers in StructuredConcurrency, two in AsyncDropChaining, FirstClassFunctions.AsyncLookup, ResultFoundation.AsyncRead and StandardList.Slow | 9 |

The nine keep the task contract of [structured concurrency](../../../../specs/structured-concurrency/requirements.md) 2 and 10, including exception delivery. Calling a declared async method returns a task. Its caller waits only where completion is demanded. Counting printed suspension operations alone would miss the two StructuredConcurrency discarded-task examples and the edge from `PackedTypes.Main` to a refused body that uses `AwaitedUpdate`.

### Owners and data flow

* `FunctionValueUses.LocalSources` replays its existing flow solution on demand. It uses the same storage locations for local assignments, aliases, tuple elements and joins. A join keeps both a replacement callback and the incoming parameter on the path without a write. Only the origin query retains symbolic reads and calls. Existing reachability queries run with that option off.
* `Flow/MemberWaits.Functions.cs` connects those sources to closed formal parameters, results, context values and invocation nodes. It follows caught calls and array fill actions too. The old rewrite inserted suspensions into five unmarked array-building members. The final trace has none. Opaque callable sources still conservatively depend on their signature. The measured precision is for this corpus.
* `WaitFacts` uses `CanWait` for members and `Suspends` for each call. The existing stage 4 rewriter consumes both. The five task-shaped delegate signatures remain shared. `TreeBuilder` uses the existing completion operation for a synchronous result in that representation. `WaitsCalls` prints `7 / 42`. Its `Quiet` returns an ordinary integer, and `Run` awaits the callback. Both take the same C# delegate type.
* The new mutable collections are `MemberWaits.values` and `contexts`. Only `Slot` inserts nodes. The existing graph solver owns propagation. `LocalSources.reads` is a per-root lazy value whose dictionary is filled only by `ReadSources` during replay. The origin option, closed-view flags and instance name are initialization-only. No new ambient state or reassigned transport field is involved.
* Duplicate homes resolved here include explicit versus implicit Result wrapping, two eligibility checks for a view, rebind safety in the emitter, and conflating a delegate's storage with a call's wait. The original blocking path serves constructors too.

## Census and sample comparison

| AllFeaturesV2 | Bodies reached | Lowered | Refused | Rejected | Crashed | Statements reached | Lowered | Refused | Stage 4 waits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Base | 3,409 | 3,392 | 17 | 0 | 0 | 12,880 | 12,369 | 511 | 153 |
| Final | 3,391 | 3,375 | 16 | 0 | 0 | 12,853 | 12,344 | 509 | 80 |

The check accepted every built body. User reach stayed at 3,359 bodies and 12,753 statements. `ResultFoundation.Resources.Wrap` moved two statements into the lowered column, now 12,244. Direct Result wrapping removed 18 standard factory and constructor bodies totalling 27 statements from reach. The constructor refusal happened after the body check. The full staged orchestrator still stops at the query requiring an expression tree.

`samples.sh` moved from **109 to 111 matches across 124 projects**, or **104 to 106 of 115 runnable samples**. Refusals fell from 15 to 13. Both scans had zero differing outputs and zero generated C# failures. Prior successful executables kept their stdout bytes. Library builds and the five tests in `Testing` use success status. Test runner paths and timings vary.

## Pipeline differences

Of 207 probe projects, 176 succeeded identically and 16 gave the same diagnostic. The other 15 are accounted for below. Comparing against the 203 original projects also found 183 unchanged staged successes, 16 unchanged staged diagnostics and the same intentional exceptional exit. Only the three assigned probes changed. The comparison used exit status, stdout bytes and diagnostics with scratch directory names normalized.

| Disposition | Programs | Reason |
| --- | --- | --- |
| Fixed | `CallWaitingConstructor`, `SubstructuralFieldDiscipline`, `ResultFoundation` | All now match. During the work a fresh payload printed its drop before the lent read. Extending its loan restored the read-before-drop order. |
| Kept | `AbstractAfterRebind`, `ArgumentRefReturnPack` | The widening and lifetime requirements above settle the runtime failure and escape respectively. |
| Kept | `WaitsConstructor` | Standard gives MIST0627 on the parameterless delegating constructor. Staged prints `17` twice, once inside the constructor and once from the completed instance, as required by structured concurrency 5. |
| Expected | `L00`, `L03`, `L05`, `L06` | Saved reads precede a conversion, formatting, an abstract getter and list inspection respectively. |
| Expected | `L01`, `L02` | The throwing initializer prevents the bump. The pattern copy occurs at transfer. |
| Expected | `ConstructorThatThrows` | Both exit 134. Staged unwinds the acquired field. |
| Expected | `ArgumentIndexerRef` | Staged lends the index and prints two twos. Standard reports MIST0626. |
| Expected | `StructMemberThatWaits` | Completing on the receiver preserves the write of 7. |
| Expected | `CallWaitingExtension`, `CallWaitingPattern`, `FunctionsWait` | Standard reports MIST0627. Staged completes the waiting accessors. These prior differences are detailed in [wave three](wave-3.md). |
| Expected | `DropSemantics`, `EnumObjects`, `NewtypeClones`, `OpenUnions`, `PackedTypes`, `ProofArithmetic`, `RuntimeDependentValues`, `StandardList`, `StandardSurface` | The same nine staged MIST0736 messages remain for the query, optional storage, supplied string member, closing collision, missing routes, missing primitive signature and supplied collection shapes. |
| Expected | `ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions` | Both pipelines retain the same MIST0108 entry-point refusal. |

The other new probes agree on both pipelines. `WaitsView` prints `first / second` through the same readonly method on both implementations. An extra scratch check of the implicit constructor with a field initializer printed `23` on staged. `WaitsPack` and `WaitsCalls` are described above.

## Stopping conditions and checks

1. **No missing analysis decision forced a stage to judge behavior.** Outside the door the only analysis import is `Mist.ProgramAnalysis.Content`. Wait decisions and source lifetime checks come through facts.
2. **No position rule.** Value flow follows bound expressions, closed targets and existing storage identities. Tests vary the order of reaching a view slot and its constructor, reassign a local callback and vary actual arguments at a fixed invocation.
3. **No forbidden mechanism.** No imports from the old emitter or changes to its Emitter and Lowering folders, the rule directory, program model or Storm. The only tracked source match outside those emitter folders for thread or async local storage is a C# type name emitted for context cells. Assembly inspection found nine generated parser thread statics covered by the Storm exclusion. The 2,722 writable static fields under analysis, model and staged namespaces were compiler-generated delegate caches. No static collection or mutable static field was added.

The shared delegate representation still uses synchronous completion for a known synchronous result. Waiting constructors share the existing risk of blocking a thread under a custom synchronization context. Unknown views with inheritance or ref slots retain their existing limits. A scratch variation of `WaitsPack` with two preceding arguments, including a block local passed by value, gets MIST0657 even with an outer ref target on both pipelines and on the base staged compiler. The existing rule is unchanged.

The wider operator family in `ProofArithmetic` also exposed unrelated numeric conversion and literal emission problems in a trial. Those changes are outside this branch.

## Validation

The runs used .NET SDK 10.0.113, macOS background priority and `DOTNET_USE_POLLING_FILE_WATCHER=1`. The standard orchestrator matched all 112,314 baseline bytes across 3,863 lines. Scratch evidence is under `TestResults/waits` in this worktree. The wait traces are diagnostic experiments. No trace hooks ship.

* Tier 1 covers the blocking convention and both view reach orders with a stubbed lowering callback. Tier 2 uses hand-built bodies for moving projections, Result cases, borrowed payload lifetimes, ref escapes and callback flow. The final focused ledger `TestResults/ledger/20261227-160204-4-Tfsy0U` passed 208 tests. No new test parses source or compiles a program.
* `dotnet build Mist.slnx` and the final no-restore rebuild succeeded with no warnings or errors. The initial IDE0061 format error on a test helper was corrected with a block body. Final `dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
* A second staged pass over all 207 probes reproduced stdout, exits, diagnostics and generated C# file bytes. The join adjustment received a further 42-project replay covering projects with explicit function or async spellings, all four new programs and the assigned probes. There were no differences. Two final census passes also produced identical TSV files.
* The final `dotnet test Mist.slnx` run through the ledger with current binaries passed 39,810 tests in four assemblies, with zero failures or skips. `TestResults/ledger/20261227-160215-5-eXSrKz` has the summary and an empty failure file. The two post-change sample tables matched, as did generated C# and program results for all 123 projects outside the test runner. The runner passed five tests on each pipeline.
